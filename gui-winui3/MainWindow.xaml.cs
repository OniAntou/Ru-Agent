using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Microsoft.UI.Xaml.Automation;
using RuAgent.Hosting;
using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;
using RuApp.Views;

namespace RuApp
{
    public sealed partial class MainWindow : Window
    {
        private readonly RuAppComposition _composition;
        private readonly IRuBackendSessionProvider _backendProvider;
        private Task<BackendSession?>? _prestartedBackend;
        private ApiService? _apiService;
        private HealthStatusService? _healthStatusService;
        private readonly StartupCancellationScope _startup = new();
        private Task _startupTask = Task.CompletedTask;
        private bool _closed;
        private bool _startupSurfaceReady;

        private ChatView? _chatView;
        private SettingsView? _settingsView;
        private bool _settingsViewInitialized;
        private LogView? _logView;
        private DiagnosticsView? _diagnosticsView;
        private AgentRunController? _agentController;
        private AuditLogPanel? _auditPanel;
        private DispatcherTimer? _sessionsTimer;
        private ProviderCatalogController? _providerCatalogController;
        private GroupedProviderCatalogController? _groupedCatalogs;
        private DispatcherTimer? _providerCatalogTimer;
        private Microsoft.UI.Windowing.AppWindow? _appWindow;

        public static MainWindow? Instance { get; private set; }

        /// <summary>Last applied theme, so views can gate theme-bound decoration.</summary>
        internal static UiTheme CurrentTheme { get; private set; } = UiTheme.Light;

        /// <summary>The sidebar's sessions, groups and session workflows.</summary>
        internal SessionSidebarViewModel Sidebar { get; }

        /// <summary>Startup, Host status, navigation, Settings sync and title-bar state.</summary>
        internal ShellViewModel Shell { get; }

        public ObservableCollection<SessionInfo> Sessions => Sidebar.Sessions;

        public MainWindow()
            : this(RuAppComposition.Production())
        {
        }

        public MainWindow(RuAppComposition composition, Task<BackendSession?>? prestartedBackend = null)
        {
            _composition = composition ?? throw new ArgumentNullException(nameof(composition));
            _backendProvider = composition.BackendProvider;
            _prestartedBackend = prestartedBackend;
            Instance = this;
            Sidebar = new SessionSidebarViewModel(
                new ApiSessionListBackend(() => _apiService),
                action =>
                {
                    if (!DispatcherQueue.TryEnqueue(() => action()))
                    {
                        throw new OperationCanceledException("The window dispatcher rejected a sidebar callback.");
                    }
                });
            Sidebar.Rendered += OnSidebarRendered;
            Sidebar.ActionFailed += SetSessionActionError;
            Shell = new ShellViewModel(
                new HostShellBackend(
                    _backendProvider,
                    composition,
                    () => _apiService,
                    () => _healthStatusService,
                    () => _providerCatalogController,
                    () => _groupedCatalogs,
                    RebindBackendAsync),
                action =>
                {
                    if (!DispatcherQueue.TryEnqueue(() => action()))
                    {
                        throw new OperationCanceledException("The window dispatcher rejected a shell callback.");
                    }
                });
            Shell.PropertyChanged += OnShellPropertyChanged;
            Shell.ProjectRootResolved += OnProjectRootResolved;
            Shell.ChatPresetChosen += preset => _chatView?.SetAgentPreset(preset);
            InitializeCommandPalette();
            try
            {
                this.InitializeComponent();
                // Menus grow from where they were asked for.
                ((UIElement)Content).AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(
                    (_, e) => Services.MenuMotion.RecordPress(e.GetCurrentPoint(null).Position)), handledEventsToo: true);
                InitializeSessionTitleMotion();
            SidebarResizer.WidthRequested += OnSidebarWidthRequested;
                this.Title = "Ru — Conversational Runtime";

                this.Closed += OnWindowClosed;
                // The Host boots independently of the rest of the window's composition.
                // Kick it off before the title bar, appearance and notification setup so
                // those overlap its startup instead of adding to the wait for data.
                _startupTask = InitializeAppSafelyAsync();

                try
                {
                    this.ExtendsContentIntoTitleBar = true;
                    this.SetTitleBar(AppTitleBar);

                    var windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
                    var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(windowHandle);
                    _appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
                    _appWindow?.SetIcon(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "AppIcon.ico"));
                }
                catch (Exception ex)
                {
                    GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] TitleBar setup failed: {ex.Message}");
                }

                ApplyTheme(Shell.Theme);
                InitializeAppearance();
                InitializeSidebarHoverEffects();
                InitializeSidePanelToggle();
                InitializeNotifications();
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.WriteCrashEvent(ex);
                throw;
            }
        }

        private void OnShellPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(ShellViewModel.Theme):
                    ApplyTheme(Shell.Theme);
                    _settingsView?.SetCurrentTheme(Shell.Theme);
                    break;
                case nameof(ShellViewModel.SettingsPreset):
                    _settingsView?.SetCurrentPreset(Shell.SettingsPreset);
                    break;
                case nameof(ShellViewModel.StartupPhase):
                    ApplyWelcomeStatus();
                    break;
                case nameof(ShellViewModel.IsBackendLive):
                    ApplyBackendLiveness();
                    break;
            }
        }

        private void ApplyWelcomeStatus()
        {
            var presentation = StartupScreenPresentation.For(Shell.StartupPhase, _startupSurfaceReady);
            WelcomeOverlay?.SetStatus(presentation.StatusText, presentation.IsReady, presentation.IsError);
        }

        /// <summary>The polls run only while a Host session is up.</summary>
        private void ApplyBackendLiveness()
        {
            if (!Shell.IsBackendLive)
            {
                _sessionsTimer?.Stop();
                _providerCatalogTimer?.Stop();
                return;
            }

            _sessionsTimer?.Start();
            if (Shell.Destination == ShellDestination.Chat)
            {
                _providerCatalogTimer?.Start();
            }
        }

        private Brush StatusBrush(ShellStatusTone tone) => (Brush)Application.Current.Resources[tone switch
        {
            ShellStatusTone.Ready => "RuSuccessBrush",
            ShellStatusTone.Danger => "RuDangerBrush",
            _ => "RuWarningBrush",
        }];

        private void OnProjectRootResolved(string projectRoot) =>
            Sidebar.SetAppRoot(AgentWorkspaceSelection.DefaultForApplication(projectRoot, _composition.IsHarness));

        private bool _hasAppliedTheme;

        private void ApplyTheme(UiTheme theme)
        {
            // The palette swap itself cannot be animated — ThemeResource bindings
            // only re-resolve on a theme change — so the shell fades through the
            // flip instead of blinking from one theme to the other. The first apply
            // is the startup theme and lands instantly, before the window is up.
            if (!_hasAppliedTheme)
            {
                _hasAppliedTheme = true;
                ApplyThemeCore(theme);
                return;
            }

            Services.UiMotion.SwapContent(ShellRoot, () => ApplyThemeCore(theme));
        }

        private void ApplyThemeCore(UiTheme theme)
        {
            CurrentTheme = theme;
            bool isDark = RuApp.Services.RuThemePalettes.IsDark(theme);
            var target = isDark ? ElementTheme.Dark : ElementTheme.Light;

            // The pack is written into the active base dictionary, so flip the
            // requested theme around the write: ThemeResource bindings only
            // re-resolve on a theme change, and the dark packs share the Dark base.
            if (ShellRoot.RequestedTheme == target)
            {
                ShellRoot.RequestedTheme = isDark ? ElementTheme.Light : ElementTheme.Dark;
            }
            RuApp.Services.RuThemePalettes.Apply(theme, AppearancePaletteFor(theme));
            ShellRoot.RequestedTheme = target;

            ApplyTitleBarTheme();
            RefreshNavColors();
            NebulaSky.Refresh();
        }

        private void ApplyTitleBarTheme()
        {
            if (_appWindow?.TitleBar is not { } titleBar)
            {
                return;
            }

            // The native title bar takes Colors, but they come from the theme
            // palette so the chrome cannot drift from the app theme.
            var foreground = ((SolidColorBrush)Application.Current.Resources["RuInkBrush"]).Color;
            var muted = ((SolidColorBrush)Application.Current.Resources["RuMutedBrush"]).Color;
            var hover = ((SolidColorBrush)Application.Current.Resources["RuAccentSoftBrush"]).Color;
            var pressed = ((SolidColorBrush)Application.Current.Resources["RuLineBrush"]).Color;

            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonHoverBackgroundColor = hover;
            titleBar.ButtonPressedForegroundColor = foreground;
            titleBar.ButtonPressedBackgroundColor = pressed;
            titleBar.ButtonInactiveForegroundColor = muted;
            titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        }

        private async Task InitializeAppSafelyAsync()
        {
            try { await InitializeAppAsync(); }
            catch (OperationCanceledException) when (_startup.Token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.WriteCrashEvent(ex);
                if (!_closed)
                {
                    Shell.ReportError("Could not start Ru. Please check the logs.");
                    WelcomeOverlay?.SetStatus("Ru couldn't finish starting. Open the app to review its status.",
                        isReady: true, isError: true);
                }
            }
        }

        private async Task InitializeAppAsync()
        {
            SidebarSessionList.ItemsSource = Sidebar.Rows;
            InitializeSidebarMotion();

            // The shell publishes the project root before it starts the Host, so
            // section chrome and workspace pins render without waiting for it.
            var prestartedBackend = _prestartedBackend;
            _prestartedBackend = null;
            BackendSession? backendSession = await _startup.RunAsync(token => Shell.StartAsync(token, prestartedBackend));
            if (backendSession != null)
            {
                _apiService = CreateApiService(backendSession);
                // The first sidebar page is independent of the remaining view setup. Start
                // it now so its loopback round trip overlaps construction of the chat and
                // settings surfaces instead of waiting behind them.
                Sidebar.SetRefreshActive(true);
                var sidebarRefreshTask = Sidebar.RefreshAsync();
                var catalogService = new ProviderCatalogService(_apiService);
                _providerCatalogController = new ProviderCatalogController(catalogService);
                _groupedCatalogs = new GroupedProviderCatalogController(catalogService);
                _providerCatalogTimer = new DispatcherTimer { Interval = ProviderCatalogController.PollInterval };
                _providerCatalogTimer.Tick += async (_, __) =>
                {
                    await (_providerCatalogController?.RefreshIfDueAsync() ?? Task.FromResult(false));
                    await (_groupedCatalogs?.RefreshIfDueAsync() ?? Task.FromResult(false));
                };
                _healthStatusService = new HealthStatusService(
                    _apiService,
                    () => _backendProvider.Session != null);

                _agentController = _composition.CreateAgentRunController(this.DispatcherQueue);
                AttachNotifications(_agentController);

                _chatView = new ChatView();
                _chatView.ViewModeChanged += NebulaSky.Refresh;
                _chatView.Initialize(
                    _apiService,
                    _composition.HarnessEvents,
                    _composition.HarnessScenario,
                    _agentController,
                    Sidebar.AppRoot,
                    _providerCatalogController,
                    _groupedCatalogs);
                // The trust prompt names the run's folder from the Host's session record.
                _chatView.SessionWorkspaceResolver = sessionId =>
                    Sidebar.Sessions.FirstOrDefault(session => session.Id == sessionId)?.WorkspacePath;
                _chatView.WorkspaceChoicesProvider = () => WorkspaceChoicePresenter.Build(
                    Sidebar.Groups, Sidebar.AppRoot, _chatView.CurrentWorkspace, _chatView.CurrentWorkspaceIsScratch);
                _chatView.WorkspaceChosen += OnChatWorkspaceChosen;
                _chatView.NoWorkspaceChosen += OnChatNoWorkspaceChosen;
                _chatView.AddWorkspaceRequested += OnChatAddWorkspaceRequested;
                _chatView.SessionOpened += OnChatSessionOpened;
                _chatView.SessionStarted += OnChatSessionStarted;
                _chatView.SessionReferenceOpenRequested += OnChatSessionReferenceOpenRequested;
                _chatView.SessionPresetAdopted += OnChatSessionPresetAdopted;
                // A failure message that offers to open provider settings needs the
                // window: the settings surface belongs to it, not to the transcript.
                _chatView.ProviderSettingsRequested += OnProviderSettingsRequested;

                _settingsView = new SettingsView();
                _settingsView.UpdateAvailabilityChanged += Shell.SetUpdateAvailable;
                _settingsView.UpdateFound += NotifyUpdateAvailable;
                _settingsView.CanInstallUpdate = () => _agentController?.IsBusy != true && _agentController?.CanCancel != true;
                _settingsView.UpdateRestartRequested += () => { _updateHandOff = true; Close(); };
                // The Settings API is attached on first open: its provider list, key scan
                // and local-model probes are several seconds of work the chat surface and
                // sidebar must not wait behind at startup.
                _settingsView.ConfigureApprovalRules(
                    () => _agentController?.ApprovalRules,
                    () => Sidebar.Sessions
                        .Where(session => !string.IsNullOrWhiteSpace(session.WorkspaceId))
                        .Select(session => new ViewModels.ApprovalRuleWorkspace(
                            session.WorkspaceId!,
                            session.WorkspacePath ?? session.WorkspaceLabel ?? session.WorkspaceId!))
                        .ToList());
                _settingsView.SetCurrentTheme(Shell.Theme);
                Shell.ShowChatPreset(_chatView.CurrentAgentPreset);
                _settingsView.SetCurrentPreset(Shell.SettingsPreset);
                _settingsView.ThemeChanged += Shell.ChooseTheme;
                _settingsView.PresetChanged += Shell.ChoosePresetInSettings;
                SettingsModalContent.Content = _settingsView;
                Shell.MarkSettingsReady();
                _settingsView.StartUpdateAvailabilityChecks();
                // Passed by apply-update.ps1 when it restarts Ru after a failed install.
                if (Environment.GetCommandLineArgs().Contains("--update-failed"))
                {
                    OpenSettingsPopup();
                    _settingsView.ShowFailedInstall();
                }

                // Log, Diagnostics and Customize are cold surfaces: ViewFor builds them on
                // first navigation instead of delaying the chat surface. Customize's chat
                // subscriptions are wired here so a /skills request can open the page before
                // it exists; the lazy view creation adds no second subscription.
                _chatView.CustomizeRequested += OnChatCustomizeRequested;
                _chatView.CurrentWorkspaceChanged += OnCustomizeWorkspaceChanged;

                _auditPanel = new AuditLogPanel { Log = _composition.AuditLog };

                // The conversation surface is Agent-only.
                ContentFrame.Content = _chatView;
                SetActiveNav(NavChat);
                _providerCatalogController.SetPollingActive(true);
                _groupedCatalogs?.SetPollingActive(true);
                _ = _groupedCatalogs?.RefreshIfDueAsync();
                _providerCatalogTimer.Start();

                await _startup.RunAsync(_ => sidebarRefreshTask);

                // Reveal the shell only after the first sidebar page has been applied (or
                // its read failed). Marking the surface ready before that showed an empty
                // session list for as long as the Host took to answer.
                _startupSurfaceReady = true;
                ApplyWelcomeStatus();

                Shell.SetHealthActive(true);
                await _startup.RunAsync(_ => Shell.RefreshHealthAsync());

                _sessionsTimer = new DispatcherTimer { Interval = Services.UiTiming.SessionsPoll };
                _sessionsTimer.Tick += async (_, __) =>
                {
                    Sidebar.RefreshDisplayTimes();
                    await Shell.PollAsync(() => Sidebar.RefreshAsync());
                };
                _sessionsTimer.Start();

                if (_composition.IsHarness && WelcomeOverlay != null && !WelcomeOverlay.IsDismissed)
                {
                    _ = WelcomeOverlay.DismissAsync();
                }
            }
        }

        private ApiService CreateApiService(BackendSession backendSession)
        {
            var api = new ApiService(backendSession);
            api.RequestFailed += (_, args) =>
            {
                var err = args.Error;
                GuiDiagnosticWriter.AppendTraceLine($"[ApiService.RequestFailed] {err.Method} status={err.StatusCode} {err.ErrorType}: {err.Message}");
                GuiDiagnosticWriter.WriteApiError(err.Method, err.ErrorType, err.StatusCode);
            };
            api.SettingsSaved += OnSettingsSaved;
            return api;
        }

        private Button? _activeNavButton;

        private void InitializeSidebarHoverEffects()
        {
            SetupNavHover(NavChat);
            SetupNavHover(NavCustomize);
            SetupNavHover(NavSettings);
        }

        private void SetupNavHover(Button btn)
        {
            btn.PointerEntered += (s, e) =>
            {
                if (btn != _activeNavButton && (btn != NavSettings || !Shell.IsSettingsOpen))
                {
                    Services.UiMotion.FadeBrush(btn, Control.BackgroundProperty, (Brush)Application.Current.Resources["RuCanvasBrush"]);
                    Services.UiMotion.FadeBrush(btn, Control.ForegroundProperty, (Brush)Application.Current.Resources["RuInkBrush"]);
                }
            };
            btn.PointerExited += (s, e) =>
            {
                if (btn != _activeNavButton && (btn != NavSettings || !Shell.IsSettingsOpen))
                {
                    Services.UiMotion.FadeBrush(btn, Control.BackgroundProperty, null);
                    Services.UiMotion.FadeBrush(btn, Control.ForegroundProperty, (Brush)Application.Current.Resources["RuMutedBrush"]);
                }
            };
        }

        /// <summary>
        /// A nav fade leaves its own copy of a colour on the button, which would keep the
        /// previous theme; after a theme change the live brushes are assigned again.
        /// </summary>
        private void RefreshNavColors()
        {
            if (_activeNavButton is null) return;
            var resources = Application.Current.Resources;
            foreach (var button in new[] { NavChat, NavCustomize, NavSettings })
            {
                bool active = button == _activeNavButton;
                bool settings = button == NavSettings && Shell.IsSettingsOpen;
                button.Background = active ? (Brush)resources["RuSurfaceBrush"]
                    : settings ? (Brush)resources["RuCanvasBrush"] : null;
                button.Foreground = (Brush)resources[active || settings ? "RuInkBrush" : "RuMutedBrush"];
                button.BorderBrush = active ? (Brush)resources["RuHairlineBrush"] : null;
            }
        }

        private void SetActiveNav(Button activeBtn)
        {
            _activeNavButton = activeBtn;
            var muted = (SolidColorBrush)Application.Current.Resources["RuMutedBrush"];
            var ink = (SolidColorBrush)Application.Current.Resources["RuInkBrush"];
            var surface = (SolidColorBrush)Application.Current.Resources["RuSurfaceBrush"];
            var line = (SolidColorBrush)Application.Current.Resources["RuHairlineBrush"];
            var navCorner = UiCornerRadius.Control;

            foreach (var button in new[] { NavChat, NavCustomize, NavSettings })
            {
                Services.UiMotion.FadeBrush(button, Control.BackgroundProperty, null);
                Services.UiMotion.FadeBrush(button, Control.ForegroundProperty, muted);
                Services.UiMotion.FadeBrush(button, Control.BorderBrushProperty, null);
                button.BorderThickness = new Thickness(0);
                button.CornerRadius = navCorner;
            }

            Services.UiMotion.FadeBrush(activeBtn, Control.BackgroundProperty, surface);
            Services.UiMotion.FadeBrush(activeBtn, Control.ForegroundProperty, ink);
            Services.UiMotion.FadeBrush(activeBtn, Control.BorderBrushProperty, line);
            activeBtn.BorderThickness = new Thickness(1);
            activeBtn.CornerRadius = navCorner;
        }

        private void OnChatSessionOpened(object? sender, SessionOpenedEventArgs e)
        {
            // The session is accepted now: only here does the sidebar adopt the row's
            // workspace group and discard the unstarted draft it left, so a refused
            // switch leaves the previous row, workspace and draft untouched.
            if (Sidebar.Sessions.FirstOrDefault(session => session.Id == e.SessionId) is { } opened)
            {
                Sidebar.Select(opened);
            }
            else
            {
                Sidebar.ActivateDrafts(e.SessionId);
            }
            SyncSidebarSelection(e.SessionId);
            RecordLocation(ShellDestination.Chat, e.SessionId);
        }

        private void OnChatSessionPresetAdopted(object? sender, SessionPresetAdoptedEventArgs e)
        {
            // The Settings dropdown shows the durable choice of the session that
            // is open, not the previous session's.
            Shell.AdoptSessionPreset(e.SessionId, e.Preset, Sidebar.ActiveSessionId);
        }

        private void OnSettingsSaved(object? sender, EventArgs e) =>
            _ = Shell.ReloadAfterSettingsSavedAsync();

        private object? _settingsModalPreviousFocus;

        private void OnSettingsModalOverlaySizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
            {
                FitSettingsModalCard(e.NewSize.Width, e.NewSize.Height);
            }
        }

        /// <summary>Settings keeps a comfortable 880x560 floor, grows with a large window up to 1040x720, and always fits inside the margins.</summary>
        private void FitSettingsModalCard(double overlayWidth, double overlayHeight)
        {
            double availableWidth = Math.Max(0, overlayWidth - 48);
            double availableHeight = Math.Max(0, overlayHeight - 40);
            SettingsModalCard.Width = Math.Min(availableWidth, Math.Clamp(overlayWidth * 0.7, 880, 1040));
            SettingsModalCard.Height = Math.Min(availableHeight, Math.Clamp(overlayHeight * 0.72, 560, 720));
        }

        private void OpenSettingsPopup()
        {
            if (Shell.OpenSettings(_chatView?.CurrentAgentPreset))
                _settingsModalPreviousFocus = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement();
            bool settingsInitialized = _settingsViewInitialized;
            EnsureSettingsViewInitialized();
            ShellInteractionHost.IsEnabled = false;
            SettingsModalOverlay.Visibility = Visibility.Visible;
            Services.UiMotion.EnterModal(SettingsModalOverlay, SettingsModalCard);
            if (SettingsModalOverlay.ActualWidth > 0 && SettingsModalOverlay.ActualHeight > 0)
            {
                FitSettingsModalCard(SettingsModalOverlay.ActualWidth, SettingsModalOverlay.ActualHeight);
            }
            _settingsView?.SetCurrentTheme(Shell.Theme);
            _settingsView?.SetCurrentPreset(Shell.SettingsPreset);
            // The first open just attached the API, whose load reads settings and the
            // provider catalog; only later opens need this extra refresh.
            if (settingsInitialized) _ = _settingsView?.RefreshProviderCatalogAsync();

            Services.UiMotion.FadeBrush(NavSettings, Control.BackgroundProperty, (Brush)Application.Current.Resources["RuCanvasBrush"]);
            Services.UiMotion.FadeBrush(NavSettings, Control.ForegroundProperty, (Brush)Application.Current.Resources["RuInkBrush"]);
            CloseSettingsButton?.Focus(FocusState.Programmatic);
        }

        /// <summary>Attaches the Settings API the first time the page opens.</summary>
        private void EnsureSettingsViewInitialized()
        {
            if (_settingsView is null || _apiService is null || _settingsViewInitialized) return;
            _settingsView.Initialize(_apiService, _providerCatalogController);
            _settingsViewInitialized = true;
        }

        /// <summary>
        /// Opens settings with the provider section already showing, for a transcript
        /// message whose fix is adding or replacing a provider key.
        /// </summary>
        private void OnProviderSettingsRequested(object? sender, EventArgs e)
        {
            OpenSettingsPopup();
            _settingsView?.ShowProviders();
        }

        private void CloseSettingsPopup()
        {
            if (!Shell.CloseSettings()) return;

            _settingsView?.DismissFlyouts();
            _settingsView?.TryClearSearch();
            ShellInteractionHost.IsEnabled = true;

            if (_activeNavButton != NavSettings)
            {
                Services.UiMotion.FadeBrush(NavSettings, Control.BackgroundProperty, null);
                Services.UiMotion.FadeBrush(NavSettings, Control.ForegroundProperty, (Brush)Application.Current.Resources["RuMutedBrush"]);
            }

            // The overlay leaves with a fade; the collapse and the focus hand-back
            // follow it, unless the modal was reopened while it faded.
            Services.UiMotion.ExitModal(SettingsModalOverlay, SettingsModalCard, () =>
            {
                if (Shell.IsSettingsOpen)
                {
                    return;
                }

                SettingsModalOverlay.Visibility = Visibility.Collapsed;
                if (_settingsModalPreviousFocus is Control previousFocus)
                {
                    previousFocus.Focus(FocusState.Programmatic);
                }

                _settingsModalPreviousFocus = null;
            });
        }

        private void OnSettingsBackdropPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            CloseSettingsPopup();
        }

        private void OnSettingsCardPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            e.Handled = true;
        }

        private void OnCloseSettingsButtonClick(object sender, RoutedEventArgs e)
        {
            CloseSettingsPopup();
        }

        private void OnNavClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                if (tag == "settings")
                {
                    if (Shell.IsSettingsOpen)
                    {
                        CloseSettingsPopup();
                    }
                    else
                    {
                        OpenSettingsPopup();
                    }
                    return;
                }

                CloseSettingsPopup();
                SetActiveNav(btn);

                ApplyNavigation(Shell.Navigate(tag));
            }
        }

        private void ApplyNavigation(ShellNavigation navigation)
        {
            SeedHistoryWithTheChatBeingLeft();
            if (navigation.LeavesChat) LeaveChatSession();
            SwapNavContent(navigation.Destination);
            if (navigation.KeepsCatalogPolling)
            {
                _ = _chatView?.LoadChatModelsAsync();
                _providerCatalogController?.SetPollingActive(true);
                _groupedCatalogs?.SetPollingActive(true);
                _ = _groupedCatalogs?.RefreshIfDueAsync();
                _providerCatalogTimer?.Start();
            }
            else
            {
                _providerCatalogController?.SetPollingActive(false);
                _groupedCatalogs?.SetPollingActive(false);
                _providerCatalogTimer?.Stop();
            }
            _diagnosticsView?.SetActive(navigation.IsDiagnosticsActive);
            _logView?.SetActive(navigation.IsLogActive);
            _customizeView?.SetActive(navigation.IsCustomizeActive);
            RecordLocation(navigation.Destination, _chatView?.CurrentSessionId);
        }

        private object? ViewFor(Services.ShellDestination destination) => destination switch
        {
            Services.ShellDestination.Log => EnsureLogView(),
            Services.ShellDestination.Diagnostics => EnsureDiagnosticsView(),
            Services.ShellDestination.Audit => _auditPanel,
            Services.ShellDestination.Customize => EnsureCustomizeView(),
            _ => _chatView,
        };

        private LogView EnsureLogView()
        {
            if (_logView is not null) return _logView;
            _logView = new LogView();
            if (_apiService is not null) _logView.Initialize(_apiService);
            return _logView;
        }

        private DiagnosticsView EnsureDiagnosticsView()
        {
            if (_diagnosticsView is not null) return _diagnosticsView;
            _diagnosticsView = new DiagnosticsView();
            if (_apiService is not null) _diagnosticsView.Initialize(_apiService);
            return _diagnosticsView;
        }

        private readonly Services.NavigationContentSwap _navContentSwap = new();

        /// <summary>
        /// Shows the destination view with a dip-fade, so switching screens reads as
        /// a change instead of a flash. A newer click during the fade wins: the
        /// superseded swap stands down and the newest click owns the content frame.
        /// </summary>
        private void SwapNavContent(Services.ShellDestination destination)
        {
            var content = ViewFor(destination);
            _navContentSwap.Show(ContentFrame.Content, content,
                next => ContentFrame.Content = next,
                swap => Services.UiMotion.SwapContent(ContentFrame, swap),
                () => Services.UiMotion.Reset(ContentFrame));
        }

        private void OnToolsMenuItemClick(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuFlyoutItem item || item.Tag is not string tag)
            {
                return;
            }

            ApplyNavigation(Shell.Navigate(tag));
        }

        public void NavigateToDiagnostics(string? correlationId = null)
        {
            ApplyNavigation(Shell.Navigate("diagnostics"));
            if (!string.IsNullOrWhiteSpace(correlationId))
            {
                _diagnosticsView?.FilterByCorrelation(correlationId);
            }
        }


        /// <summary>
        /// Rebuilds the Host-bound services and views on a reconnected session. The
        /// shell has already reported the Host ready and refreshes health afterwards.
        /// </summary>
        private async Task RebindBackendAsync(BackendSession backendSession)
        {
            if (_apiService != null)
            {
                _apiService.SettingsSaved -= OnSettingsSaved;
                _apiService.Dispose();
            }
            _apiService = CreateApiService(backendSession);

            if (_providerCatalogController != null)
            {
                await _providerCatalogController.DisposeAsync();
            }
            if (_groupedCatalogs != null)
            {
                await _groupedCatalogs.DisposeAsync();
            }
            var reconnectCatalogService = new ProviderCatalogService(_apiService);
            _providerCatalogController = new ProviderCatalogController(reconnectCatalogService);
            _groupedCatalogs = new GroupedProviderCatalogController(reconnectCatalogService);
            _providerCatalogController.SetPollingActive(true);
            _groupedCatalogs.SetPollingActive(true);

            _healthStatusService = new HealthStatusService(
                _apiService,
                () => _backendProvider.Session != null);

            if (_agentController != null)
            {
                _agentController.Dispose();
            }
            _agentController = _composition.CreateAgentRunController(this.DispatcherQueue);
            AttachNotifications(_agentController);

            _chatView?.ReinitializeBackend(_apiService, _agentController, _providerCatalogController, _groupedCatalogs);
            // A Settings page that was never opened is attached on its first open with
            // the then-current service; an open one rebinds now.
            if (_settingsViewInitialized) _settingsView?.Initialize(_apiService, _providerCatalogController);
            _logView?.Initialize(_apiService);
            _diagnosticsView?.Initialize(_apiService);
            _customizeView?.Initialize(_apiService, () => _chatView?.CurrentWorkspace, () => _chatView?.CurrentWorkspaceIsScratch == true);

            await Sidebar.RefreshAsync();
        }

        private void OnWindowClosed(object sender, WindowEventArgs args)
        {
            if (_closed) return;
            _closed = true;
            ShutdownNotifications();
            _navContentSwap.Cancel();
            DisposeCustomizeView();
            StopSessionTitleWaves();
            WelcomeOverlay?.Dispose();
            NebulaSky.Dispose();
            Shell.Close();
            _startup.Cancel();
            _sessionsTimer?.Stop();
            _providerCatalogTimer?.Stop();
            Sidebar.SetRefreshActive(false);
            if (_apiService != null)
            {
                _apiService.SettingsSaved -= OnSettingsSaved;
            }
            // GUI owns Host lifetime: closing GUI should terminate the shared Host (and its Broker Job).
            // Shutdown POST runs first on a single chain, then disposal, so the
            // HttpClient cannot be disposed while the shutdown request is in flight.
            if (_apiService != null && !_updateHandOff)
            {
                var shutdownService = _apiService;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var shutdownCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        await shutdownService.ShutdownHostAsync(shutdownCts.Token);
                    }
                    catch (Exception ex)
                    {
                        GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Host shutdown failed: {ex.Message}");
                    }
                    await DisposeWindowResourcesAsync();
                });
            }
            else
            {
                _ = Task.Run(DisposeWindowResourcesAsync);
            }
        }

        private async Task DisposeWindowResourcesAsync()
        {
            // The caller is a background task because the Host shutdown POST is
            // I/O, but the views below are XAML objects: touching them from this
            // thread throws RPC_E_WRONG_THREAD. Dispose them on the UI thread.
            await RunOnDispatcherAsync(DisposeWindowResourcesOnUiThread);
            await _startupTask;
            DisposeSafely("startup", _startup.Dispose);
            await DisposeSafelyAsync("sessions sidebar", () => Sidebar.DisposeAsync());
            await DisposeSafelyAsync("shell", () => Shell.DisposeAsync());
            await DisposeSafelyAsync("provider catalog", () => _providerCatalogController?.DisposeAsync());
            _providerCatalogController = null;
            await DisposeSafelyAsync("grouped catalogs", () => _groupedCatalogs?.DisposeAsync());
            _groupedCatalogs = null;
            // The composition owns the Host process and the Broker Job, so
            // it is disposed last and unconditionally: a view that throws on the
            // way out must never leave those children running.
            DisposeSafely("composition", _composition.Dispose);
        }

        private void DisposeWindowResourcesOnUiThread()
        {
            if (_chatView != null)
            {
                ResetSidebarDrag();
                _chatView.WorkspaceChosen -= OnChatWorkspaceChosen;
                _chatView.NoWorkspaceChosen -= OnChatNoWorkspaceChosen;
                _chatView.AddWorkspaceRequested -= OnChatAddWorkspaceRequested;
                _chatView.SessionOpened -= OnChatSessionOpened;
                _chatView.SessionStarted -= OnChatSessionStarted;
                _chatView.SessionReferenceOpenRequested -= OnChatSessionReferenceOpenRequested;
                _chatView.SessionPresetAdopted -= OnChatSessionPresetAdopted;
                DisposeSafely("chat view", _chatView.Dispose);
            }

            DisposeSafely("settings view", () => _settingsView?.Dispose());
            DisposeSafely("log view", () => _logView?.Dispose());
            DisposeSafely("diagnostics view", () => _diagnosticsView?.Dispose());
            DisposeSafely("api service", () => _apiService?.Dispose());
            _healthStatusService = null;
            DisposeSafely("agent controller", () => _agentController?.Dispose());
            _agentController = null;

            if (_auditPanel != null)
            {
                _auditPanel.Log = null;
                _auditPanel = null;
            }

            if (ReferenceEquals(Instance, this))
            {
                Instance = null;
            }
        }

        private Task RunOnDispatcherAsync(Action action)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!DispatcherQueue.TryEnqueue(() =>
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] UI teardown error: {ex.Message}");
                    }

                    completion.SetResult();
                }))
            {
                // The dispatcher is gone with the window: the remaining teardown
                // still has to run so the Host process is not orphaned.
                completion.SetResult();
            }

            return completion.Task;
        }

        private static void DisposeSafely(string name, Action dispose)
        {
            try
            {
                dispose();
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Disposing {name} failed: {ex.Message}");
            }
        }

        private static async Task DisposeSafelyAsync(string name, Func<ValueTask?> dispose)
        {
            try
            {
                var pending = dispose();
                if (pending.HasValue)
                {
                    await pending.Value.ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Disposing {name} failed: {ex.Message}");
            }
        }

        private void SyncSidebarSelection(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return;
            Sidebar.NoteOpened(sessionId);
            foreach (var item in Sessions)
            {
                if (item.Id == sessionId)
                {
                    if (!ReferenceEquals(SidebarSessionList.SelectedItem, item))
                    {
                        SidebarSessionList.SelectedItem = item;
                    }
                    return;
                }
            }
        }



        // Easter egg: eight New Chat clicks inside two and a half seconds open a black hole.
        private readonly Services.ClickBurstDetector _newChatBurst = new(8, TimeSpan.FromSeconds(2.5));
        private readonly System.Diagnostics.Stopwatch _newChatClock = System.Diagnostics.Stopwatch.StartNew();

        private async void OnNewChatClick(object sender, RoutedEventArgs e)
        {
            // Compile the black hole shaders on the first click, so a burst finds them ready.
            if (ReferenceEquals(sender, NavNewChat)) Controls.BlackHoleOverlay.Prepare();
            if (ReferenceEquals(sender, NavNewChat) && _newChatBurst.Register(_newChatClock.Elapsed))
            {
                await PlayBlackHoleAsync();
                return;
            }

            await StartNewChatAsync();
        }

        /// <summary>
        /// Opens the new-chat screen. The New Chat button and a delete that removed the
        /// open chat both land here, so the caller awaits it and a failure stays a
        /// bounded status instead of a window that closes.
        /// </summary>
        private async Task<bool> StartNewChatAsync()
        {
            if (_apiService == null || _chatView == null) return false;
            try
            {
                var (target, path) = Sidebar.NewChatTarget();
                return await CreateDraftSessionAsync(target, path);
            }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] New chat failed: {ex.Message}");
                Shell.ReportError("Could not create a new chat session");
                return false;
            }
        }

        private async Task PlayBlackHoleAsync()
        {
            try
            {
                await BlackHole.PlayAsync(ShellRoot);
            }
            catch (Exception ex)
            {
                // Decoration only: a failed effect must never take the window down.
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Black hole effect failed: {ex.GetType().Name}");
            }
        }

        /// <summary>Host-confirmed scratch ownership only; path shape never decides it.</summary>
        private static bool IsScratchSession(SessionInfo session)
            => string.Equals(session.WorkspaceKind, "scratch", StringComparison.Ordinal);

        // SelectionChanged never fires for the row that is already selected, so leaving
        // Customize (or Settings) by clicking the open session needs its own handler.
        private void OnSessionItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is SessionInfo clicked
                && ReferenceEquals(SidebarSessionList.SelectedItem, clicked)
                && _chatView != null
                && Shell.Destination != Services.ShellDestination.Chat)
            {
                OnNavClick(NavChat, new RoutedEventArgs());
            }
        }

        private async void OnSessionSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                await HandleSessionSelectionChangedAsync();
            }
            catch (Exception ex)
            {
                // async void: switching sessions awaits the API, and an unhandled
                // exception here would take the process down.
                GuiDiagnosticWriter.AppendTraceLine($"[MainWindow] Session switch failed: {ex.Message}");
                SetSessionActionError("Could not open the chat");
            }
        }

        private async Task HandleSessionSelectionChangedAsync()
        {
            if (_suppressSidebarSelection)
            {
                return;
            }

            if (SidebarSessionList.SelectedItem is SessionInfo selected && _chatView != null)
            {
                long request = ++_sessionSelectionRequest;
                string? previousSessionId = Sidebar.ActiveSessionId;
                // Read the row's workspace without selecting it: the sidebar only adopts
                // the row once OpenSessionAsync accepts the switch through SessionOpened.
                var workspace = new SessionWorkspaceRequest(
                    Sidebar.WorkspaceFor(selected),
                    IsScratchSession(selected));

                // Select Chat tab if not selected
                OnNavClick(NavChat, new RoutedEventArgs());
                bool opened = await _chatView.OpenSessionAsync(selected.Id, selected.Title, workspace: workspace);

                // A refused switch left the chat on the previous session. Put the row
                // back on it so the highlight matches the transcript and selecting the
                // refused row again can retry. A newer click owns the list, so the latest
                // request restores only while its own row is still selected.
                string? restoreSessionId = SessionSwitchRefusal.SelectionToRestore(
                    opened,
                    request == _sessionSelectionRequest,
                    selected.Id,
                    (SidebarSessionList.SelectedItem as SessionInfo)?.Id,
                    previousSessionId);
                if (restoreSessionId is not null)
                {
                    RestoreSidebarSelection(restoreSessionId.Length == 0 ? null : restoreSessionId);
                    return;
                }

                if (!opened) return;

                // The open awaited, and the user may have selected another row in
                // the meantime: scrolling must follow the row still selected, not
                // the one this pass started from.
                if (SidebarSessionList.SelectedItem is SessionInfo current
                    && string.Equals(current.Id, selected.Id, StringComparison.Ordinal))
                {
                    SidebarSessionList.ScrollIntoView(selected);
                }
            }
            else if (SidebarSessionList.SelectedItem is WorkspaceGroupRow groupRow)
            {
                if (!Sidebar.SelectGroup(groupRow.Group.Key))
                {
                    _suppressSidebarSelection = true;
                    try
                    {
                        SidebarSessionList.SelectedItem = null;
                    }
                    finally
                    {
                        _suppressSidebarSelection = false;
                    }
                }
            }
            else if (SidebarSessionList.SelectedItem is not null)
            {
                _suppressSidebarSelection = true;
                try
                {
                    SidebarSessionList.SelectedItem = null;
                }
                finally
                {
                    _suppressSidebarSelection = false;
                }
            }
        }

        private long _sessionSelectionRequest;

        /// <summary>
        /// Puts the native sidebar selection back on the session that is still open without
        /// re-entering the selection handler. A session with no row clears the highlight.
        /// </summary>
        private void RestoreSidebarSelection(string? sessionId)
        {
            _suppressSidebarSelection = true;
            try
            {
                if (string.IsNullOrEmpty(sessionId) || !Sessions.Any(session => session.Id == sessionId))
                {
                    SidebarSessionList.SelectedItem = null;
                    return;
                }

                SyncSidebarSelection(sessionId);
            }
            finally
            {
                _suppressSidebarSelection = false;
            }

            if (SidebarSessionList.SelectedItem is { } restored)
            {
                SidebarSessionList.ScrollIntoView(restored);
            }
        }

        private void RootLayoutGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width <= 0)
            {
                return;
            }

            ApplyResponsiveShell(e.NewSize.Width);
        }

    }
}
