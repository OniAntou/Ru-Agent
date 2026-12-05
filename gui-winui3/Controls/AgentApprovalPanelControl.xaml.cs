using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace RuApp.Controls
{
    /// <summary>Which decision the user made on a pending approval.</summary>
    public sealed class AgentApprovalDecidedEventArgs : EventArgs
    {
        public AgentApprovalDecidedEventArgs(bool approved, string scope = "once")
        {
            Approved = approved;
            Scope = scope;
        }

        public bool Approved { get; }

        /// <summary>Approval scope: "once", "session" (external folders only), or "always" (remember as a project rule).</summary>
        public string Scope { get; }
    }

    /// <summary>
    /// The inline approval prompt: the reason, the terminal command being approved
    /// (when there is one), and the approve/deny decision.
    ///
    /// Extracted from ChatView so the prompt owns its own presentation and only
    /// reports the decision back. The view still decides when the prompt is shown
    /// and what it says.
    /// </summary>
    public sealed partial class AgentApprovalPanelControl : UserControl
    {
        /// <summary>Raised when the user approves or denies.</summary>
        public event EventHandler<AgentApprovalDecidedEventArgs>? DecisionRequested;

        /// <summary>Whether the shown approval is an external-directory ask, whose allow is a session folder grant.</summary>
        private bool _approvesSessionFolder;

        public AgentApprovalPanelControl()
        {
            InitializeComponent();
        }

        public bool IsShown => Panel.Visibility == Visibility.Visible && !RuApp.Services.UiMotion.IsLeaving(Panel);

        public bool IsDecisionEnabled => ApproveButton.IsEnabled;

        /// <summary>Summary text currently presented, for tests and diagnostics.</summary>
        public string Summary => SummaryText.Text;

        /// <summary>Command currently presented, empty when the prompt has no command.</summary>
        public string Command => CommandText.Text;

        public bool IsCommandShown => CommandContainer.Visibility == Visibility.Visible;

        /// <summary>
        /// Presents one pending approval. A blank command hides the command block, so
        /// a non-terminal approval does not show an empty code box. The approve button
        /// says what the Host will grant. On an external-directory ask every allow is a
        /// session folder grant (the Host bridges any allow of an outside folder as
        /// allow_session_directory, docs/architecture/broker.md), so the button is that
        /// grant and sends it explicitly; a separate one-time button would promise a
        /// single call the server never gives. Otherwise the label follows the Host's
        /// session approval ledger: remembered for the session on every ask whose
        /// memory the evaluator honours, single-use on an explicit rule ask, which
        /// outranks remembered allows. The remember affordance appears for every known
        /// ask reason that may become a project rule, including an external-directory
        /// ask (which remembers the folder).
        /// </summary>
        public void Show(
            string summary,
            string? command,
            bool allowSessionDirectory = false,
            bool allowRememberAlways = false,
            bool allowSessionMemory = true)
        {
            SummaryText.Text = summary ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(command))
            {
                CommandText.Text = command;
                CommandContainer.Visibility = Visibility.Visible;
            }
            else
            {
                CommandText.Text = string.Empty;
                CommandContainer.Visibility = Visibility.Collapsed;
            }

            _approvesSessionFolder = allowSessionDirectory;
            ApproveButtonLabel.Text = allowSessionDirectory
                ? "Allow folder for session"
                : allowSessionMemory
                    ? "Allow (remember for session)"
                    : "Allow once";
            AutomationProperties.SetName(
                ApproveButton,
                allowSessionDirectory
                    ? "Allow this folder for the chat session"
                    : allowSessionMemory
                        ? "Allow and remember for this chat session"
                        : "Allow this call once");

            RememberButton.Visibility = allowRememberAlways ? Visibility.Visible : Visibility.Collapsed;
            RememberButtonLabel.Text = allowSessionDirectory
                ? "Remember folder for project"
                : "Always allow";
            AutomationProperties.SetName(
                RememberButton,
                allowSessionDirectory
                    ? "Remember this folder as a project rule"
                    : "Always allow and remember this action as a project rule");

            if (allowSessionDirectory && allowRememberAlways)
            {
                // The Broker grants only the target's own folder (never a parent), and the grant covers
                // every file tool in it, reads and writes alike; say both so the scope is not a surprise.
                SessionScopeHint.Text = "Opens only this path's folder (not its parents) for reading and writing, for this chat session or remembered for this project.";
                SessionScopeHint.Visibility = Visibility.Visible;
            }
            else if (allowSessionDirectory)
            {
                SessionScopeHint.Text = "Opens only this path's folder (not its parents) for reading and writing, for this chat session.";
                SessionScopeHint.Visibility = Visibility.Visible;
            }
            else if (allowRememberAlways)
            {
                SessionScopeHint.Text = "Always allow remembers this action pattern for this project.";
                SessionScopeHint.Visibility = Visibility.Visible;
            }
            else
            {
                SessionScopeHint.Visibility = Visibility.Collapsed;
            }

            RuApp.Services.UiMotion.SetVisible(Panel, true);
        }

        /// <summary>
        /// Takes the card away. With <paramref name="handOff"/>, something else is taking
        /// its slot above the composer, so it leaves at once instead of fading beside it.
        /// </summary>
        public void Hide(bool handOff = false)
        {
            // The content stays while the card fades, so it does not leave as an empty box.
            RuApp.Services.UiMotion.SetVisible(Panel, false, animateExit: !handOff, gone: ClearPrompt);
        }

        private void ClearPrompt()
        {
            CommandText.Text = string.Empty;
            CommandContainer.Visibility = Visibility.Collapsed;
            RememberButton.Visibility = Visibility.Collapsed;
            SessionScopeHint.Visibility = Visibility.Collapsed;
        }

        /// <summary>
        /// Enables or disables the decision while a request is in flight. The buttons
        /// stay visible: hiding them mid-request would read as the prompt vanishing.
        /// </summary>
        public void SetDecisionEnabled(bool enabled)
        {
            ApproveButton.IsEnabled = enabled;
            RememberButton.IsEnabled = enabled;
            DenyButton.IsEnabled = enabled;
        }

        /// <summary>
        /// Moves focus onto Deny so a keyboard user is on the safe button, not the
        /// dangerous one.
        /// </summary>
        /// <remarks>
        /// This used to land on Approve, on the reasoning that a keyboard user should be
        /// able to decide immediately. In an app that runs arbitrary shell commands that
        /// reasoning has the wrong sign: Enter is the reflex for dismissing something, and
        /// the button under it would be the one that executes a command the user has not
        /// read. Landing on Deny means a reflexive Enter answers "no" and the agent asks
        /// again, which costs a round trip. Landing on Approve means a reflexive Enter
        /// runs the command.
        ///
        /// Deny is not the only way out either. Escape answers Deny from anywhere in the
        /// panel, and Tab reaches Approve in one press, so nothing is hidden from a user
        /// who means to approve — it just is not what happens to the user who does not
        /// look.
        /// </remarks>
        public void FocusDecision() => DenyButton?.Focus(FocusState.Programmatic);

        /// <summary>
        /// Escape, from any part of the panel, answers Deny.
        /// </summary>
        /// <remarks>
        /// Hooked here rather than on the chat surface so the prompt answers Escape in
        /// its own voice wherever its focus happens to be. It bubbles from the buttons,
        /// so it does not matter which of the three the user reached with Tab.
        /// </remarks>
        private void OnPanelKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Escape || !IsDecisionEnabled || !IsShown)
            {
                return;
            }

            e.Handled = true;
            DecisionRequested?.Invoke(this, new AgentApprovalDecidedEventArgs(approved: false));
        }

        private void OnApproveClick(object sender, RoutedEventArgs e) =>
            Decide(new AgentApprovalDecidedEventArgs(
                approved: true,
                scope: _approvesSessionFolder ? "session" : "once"));

        private void OnRememberClick(object sender, RoutedEventArgs e) =>
            Decide(new AgentApprovalDecidedEventArgs(approved: true, scope: "always"));

        private void OnDenyClick(object sender, RoutedEventArgs e) =>
            Decide(new AgentApprovalDecidedEventArgs(approved: false));

        // A card that is fading out can still hold keyboard focus; it decides nothing.
        private void Decide(AgentApprovalDecidedEventArgs decision)
        {
            if (IsShown) DecisionRequested?.Invoke(this, decision);
        }
    }
}
