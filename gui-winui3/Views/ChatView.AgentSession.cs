using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Dispatching;
using Windows.Foundation;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Controls;
using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;
using Windows.Storage.Streams;
using System.IO;

namespace RuApp.Views
{
    public sealed partial class ChatView
    {
        /// <summary>
        /// Full Access is confirmed once per open session: keyed by the active session
        /// id and open generation, so switching away, reopening the session or starting
        /// a new chat asks again, and a declined dialog clears it.
        /// </summary>
        private readonly FullAccessConfirmation _fullAccessConfirmation = new();

        private async Task<SessionInfo> CreateValidatedAgentSessionAsync(CancellationToken cancellationToken)
        {
            if (_apiService is null)
            {
                throw new InvalidOperationException("Backend session is unavailable.");
            }

            SessionInfo? created = await _apiService.CreateSessionAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            string? sessionId = created?.Id?.Trim();
            if (created is null || !AgentSessionSelection.IsValid(sessionId))
            {
                throw new AgentApiException(
                    "session_create_failed",
                    "Could not create a session for Coding Agent.");
            }

            return created;
        }

        private async Task<string> RecoverAgentSessionAsync(
            CancellationToken cancellationToken,
            string expectedSessionId,
            long expectedGeneration)
        {
            SessionInfo created = await CreateValidatedAgentSessionAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(_activeSessionId, expectedSessionId, StringComparison.Ordinal)
                || _sessionOpenGeneration != expectedGeneration)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            string sessionId = created.Id.Trim();

            ActivateSession(sessionId);
            Presets.ForgetStoredVersion();
            ClearAgentActivities();

            DetachAgentActivitiesFromMessages();
            Messages.Clear();
            UpdateViewMode();
            SessionOpened?.Invoke(
                this,
                new SessionOpenedEventArgs(
                    sessionId,
                    created.Title ?? "New Conversation"));
            return sessionId;
        }

        private async Task EnsureAgentSessionAsync(
            CancellationToken cancellationToken,
            long? expectedGeneration = null)
        {
            if (AgentSessionSelection.IsValid(_activeSessionId))
            {
                return;
            }

            SessionInfo created = await CreateValidatedAgentSessionAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (expectedGeneration is long generation && generation != _sessionOpenGeneration)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            string validSessionId = created.Id.Trim();
            ActivateSession(validSessionId);
            await ApplyPendingAdvisorAsync(validSessionId);
            SessionOpened?.Invoke(
                this,
                new SessionOpenedEventArgs(
                    validSessionId,
                    created.Title ?? "New Conversation"));
        }

        private Task<long> EnsureAgentPresetAsync(
            AgentPermissionPreset preset,
            CancellationToken cancellationToken)
        {
            if (_agentController is null)
            {
                throw new InvalidOperationException("Agent controller is unavailable.");
            }

            string requestedSessionId = _activeSessionId;
            long requestedGeneration = _sessionOpenGeneration;
            return Presets.EnsureStoredAsync(
                preset,
                requestedSessionId,
                () => requestedGeneration == _sessionOpenGeneration
                    && string.Equals(requestedSessionId, _activeSessionId, StringComparison.Ordinal),
                cancellationToken);
        }

        private async Task<bool> ConfirmFullAccessAsync()
        {
            // Capture the open session before the dialog: a confirmation belongs to
            // the session/open it was shown for, never to whatever becomes active
            // while the dialog is up.
            string sessionId = _activeSessionId;
            long generation = _sessionOpenGeneration;
            if (_fullAccessConfirmation.IsConfirmed(sessionId, generation))
            {
                return true;
            }

            if (XamlRoot is null)
            {
                return false;
            }

            var dialog = new ContentDialog
            {
                Title = "Allow Full Access for this session?",
                Content = "Full Access skips terminal approval prompts. Commands run as the current Windows user and may read or write outside the workspace or use the network. Process timeout, output, and cancellation controls still apply.",
                PrimaryButtonText = "Allow",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = XamlRoot,
            };
            bool allowed = await ContentDialogGate.ShowAsync(dialog) == ContentDialogResult.Primary;
            if (allowed
                && string.Equals(sessionId, _activeSessionId, StringComparison.Ordinal)
                && generation == _sessionOpenGeneration)
            {
                _fullAccessConfirmation.Confirm(sessionId, generation);
                return true;
            }

            // A cancelled dialog, or one answered after the open session changed,
            // permits nothing and leaves no earlier confirmation set.
            _fullAccessConfirmation.Clear();
            return false;
        }

        private bool IsProjectRootWorkspace(string? workspace)
        {
            if (string.IsNullOrWhiteSpace(workspace))
            {
                return true;
            }

            string normalizedWorkspace = workspace.Trim().TrimEnd('\\', '/');

            if (!string.IsNullOrWhiteSpace(_defaultAgentWorkspace))
            {
                string normDefault = _defaultAgentWorkspace.Trim().TrimEnd('\\', '/');
                if (string.Equals(normalizedWorkspace, normDefault, StringComparison.OrdinalIgnoreCase)
                    || normalizedWorkspace.StartsWith(normDefault + "\\", StringComparison.OrdinalIgnoreCase)
                    || normalizedWorkspace.StartsWith(normDefault + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            string currentDir = Environment.CurrentDirectory.Trim().TrimEnd('\\', '/');
            if (string.Equals(normalizedWorkspace, currentDir, StringComparison.OrdinalIgnoreCase)
                || normalizedWorkspace.StartsWith(currentDir + "\\", StringComparison.OrdinalIgnoreCase)
                || normalizedWorkspace.StartsWith(currentDir + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Remembers the one open conversation the user confirmed Full Access for. The
    /// key is the active session id plus its open generation, so a session switch,
    /// reopen, new chat or declined dialog asks again; a confirmation can never
    /// cover another session.
    /// </summary>
    internal sealed class FullAccessConfirmation
    {
        private string? _sessionId;
        private long _generation;

        internal bool IsConfirmed(string? sessionId, long generation) =>
            !string.IsNullOrEmpty(sessionId)
            && _generation == generation
            && string.Equals(_sessionId, sessionId, StringComparison.Ordinal);

        internal void Confirm(string sessionId, long generation)
        {
            _sessionId = sessionId;
            _generation = generation;
        }

        internal void Clear()
        {
            _sessionId = null;
            _generation = 0;
        }
    }
}
