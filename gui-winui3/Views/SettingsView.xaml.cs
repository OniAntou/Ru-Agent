using System;
using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;

using RuAgent.Protocol.Harness;
namespace RuApp.Views
{
    /// <summary>
    /// Renders <see cref="SettingsViewModel"/>. Decisions about providers, keys, autosave
    /// and the connection test live in the view model; this class owns only what needs
    /// WinUI: brushes, flyouts, layout measurement and the transcript-size specimens.
    /// </summary>
    public sealed partial class SettingsView : UserControl, IDisposable
    {
        private ProviderCatalogController? _providerCatalogController;
        private bool _ownsProviderCatalogController;

        public SettingsViewModel ViewModel { get; }

        public AgentActivityDisplayPreferences ActivityFeedPreferences => AgentActivityDisplayPreferences.Instance;

        /// <summary>The remembered approval rules page.</summary>
        public ViewModels.ApprovalRulesViewModel Rules { get; }

        private Func<Services.IApprovalRulesClient?> _rulesClient = () => null;
        private Func<IReadOnlyList<ViewModels.ApprovalRuleWorkspace>> _rulesWorkspaces = () => [];

        /// <summary>Where the rules page reads from: the run controller's client and the sidebar's workspaces.</summary>
        public void ConfigureApprovalRules(
            Func<Services.IApprovalRulesClient?> client,
            Func<IReadOnlyList<ViewModels.ApprovalRuleWorkspace>> workspaces)
        {
            _rulesClient = client ?? throw new ArgumentNullException(nameof(client));
            _rulesWorkspaces = workspaces ?? throw new ArgumentNullException(nameof(workspaces));
        }

        public event Action<UiTheme>? ThemeChanged
        {
            add => ViewModel.ThemeChanged += value;
            remove => ViewModel.ThemeChanged -= value;
        }

        public event Action<AgentPermissionPreset>? PresetChanged
        {
            add => ViewModel.PresetChanged += value;
            remove => ViewModel.PresetChanged -= value;
        }

        /// <summary>
        /// The stored conversation text size, read once at construction so the picker
        /// opens on the size the transcript is already using.
        /// </summary>
        private double _transcriptSize = TranscriptTypography.Instance.MessageFontSize;


        public SettingsView()
        {
            ViewModel = new SettingsViewModel(DispatchToUi)
            {
                // ChatGPT sign-in opens OpenAI's page in the user's own browser (ADR 0060).
                OpenBrowser = async uri => await Windows.System.Launcher.LaunchUriAsync(uri),
            };
            Rules = new ViewModels.ApprovalRulesViewModel(() => _rulesClient(), () => _rulesWorkspaces());
            this.InitializeComponent();
            InitializeSettingsLayout();
            InitializeUpdates();
            InitChoiceControls();
            InitializeSegmentThumbs();
            InitTranscriptSizeOptions();
            InitializeActivityStyleChoice();
            InitializeSettingsHoverEffects();
            InitializeAppearanceSettings();
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewModel.ProviderPickerCommitted += OnProviderPickerCommitted;
            if (ProviderButton?.Flyout is Flyout providerFlyout)
            {
                providerFlyout.Opening += OnProviderFlyoutOpening;
            }
        }

        public void SetCurrentTheme(UiTheme theme)
        {
            ViewModel.SetCurrentTheme(theme);
            SetAppearanceTheme(theme);
            // A rail fade leaves its own copy of the colour on the button, which would keep
            // the previous theme; selecting the shown tab again binds the live brushes.
            if (_shownTab is { } shown) SelectTab(shown);
        }

        public void SetCurrentPreset(AgentPermissionPreset preset) => ViewModel.SetCurrentPreset(preset);

        public void SetCurrentProvider(string backendChoice) => ViewModel.SetCurrentProvider(backendChoice);

        public void Initialize(ApiService apiService, ProviderCatalogController? providerCatalogController = null)
        {
            // A previous Initialize that owned its controller must not leave it behind
            // when the view is re-initialized against a new backend.
            DisposeOwnedProviderCatalogController();
            _providerCatalogController = providerCatalogController ?? new ProviderCatalogController(new ProviderCatalogService(apiService));
            _ownsProviderCatalogController = providerCatalogController is null;
            var customEditor = new CustomProviderEditorViewModel(new ApiCustomProviderBackend(apiService));
            ViewModel.AttachCustomEditor(customEditor);
            CustomProviderEditor.Attach(customEditor);
            _ = ViewModel.AttachAsync(new ApiSettingsBackend(apiService), new ProviderCatalogSession(_providerCatalogController));
            LoadComposerSendPreferences();
            LoadNotificationPreferences();
            _autoCompactApi = apiService;
            _ = LoadAutoCompactAsync();
            AttachModelFallback(apiService);
            _aiTitlesAndSummariesApi = apiService;
            _ = LoadAiTitlesAndSummariesAsync();
        }

        public Task RefreshProviderCatalogAsync()
        {
            // Called each time Settings opens: a local server may have started since (ADR 0063).
            _ = ViewModel.DetectLocalModelsCommand.ExecuteAsync(null);
            _ = LoadAutoCompactAsync();
            _ = LoadModelFallbackAsync();
            _ = LoadAiTitlesAndSummariesAsync();
            return ViewModel.RefreshCatalogAsync();
        }

        private void DispatchToUi(Action action)
        {
            if (DispatcherQueue.HasThreadAccess)
            {
                action();
            }
            else if (!DispatcherQueue.TryEnqueue(() => action()))
            {
                GuiDiagnosticWriter.AppendTraceLine("[Settings] dispatcher rejected a view model update during shutdown.");
            }
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(SettingsViewModel.ThemeChoice):
                    RefreshThemeUI();
                    break;
                case nameof(SettingsViewModel.PresetChoice):
                    RefreshPresetUI();
                    break;
                case nameof(SettingsViewModel.IsCustomEditorOpen):
                    if (ViewModel.IsCustomEditorOpen)
                        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, CustomProviderEditor.FocusFirstField);
                    break;
                case nameof(SettingsViewModel.IsProviderEditorOpen):
                    if (ViewModel.IsProviderEditorOpen) FocusProviderEditor();
                    else DispatcherQueue.TryEnqueue(() =>
                    {
                        if (!ViewModel.IsProviderEditorOpen && IsLoaded) ProviderButton.Focus(FocusState.Programmatic);
                    });
                    break;
            }
        }

        /// <summary>Maps a status tone to its theme brush; used by x:Bind.</summary>
        public Brush ToneBrush(string tone) => (Brush)Application.Current.Resources[tone switch
        {
            ProviderConnectionTest.SuccessTone => "RuSuccessBrush",
            ProviderConnectionTest.ErrorTone => "RuDangerBrush",
            _ => "RuMutedBrush",
        }];

        /// <summary>Maps a status tone to its glyph; used by x:Bind.</summary>
        public string ToneGlyph(string tone) => tone switch
        {
            ProviderConnectionTest.SuccessTone => "",
            ProviderConnectionTest.ErrorTone => "",
            _ => "",
        };

        private void RefreshThemeUI()
        {
            if (ThemeChoice == null) return;
            var current = ViewModel.ThemeChoice;
            foreach (var segment in new[] { ThemeLightOption, ThemeDarkOption, ThemeNebulaOption })
                segment.IsChecked = string.Equals(segment.Tag as string, current, StringComparison.OrdinalIgnoreCase);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(ThemeChoice, current);
            PlaceSegmentThumb(ThemeThumb);
        }

        private void RefreshPresetUI()
        {
            if (PresetChoice == null) return;
            var current = ViewModel.PresetChoice;
            foreach (var card in new[] { PresetPlanOption, PresetStandardOption, PresetFullAccessOption })
                card.IsChecked = string.Equals(card.Tag as string, current, StringComparison.OrdinalIgnoreCase);
            UiMotion.SetVisible(FullAccessNotice, string.Equals(current, "full_access", StringComparison.OrdinalIgnoreCase));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(PresetChoice, current);
        }

        private void InitChoiceControls()
        {
            RefreshThemeUI();
            RefreshPresetUI();
        }

        /// <summary>
        /// Builds the conversation text size rows and selects the stored size.
        /// </summary>
        /// <remarks>
        /// Rows are created rather than declared because the range belongs to
        /// <see cref="TranscriptFontSizeStore"/>: a declared list would be a second
        /// copy of it, and the two could disagree.
        /// </remarks>
        private void InitTranscriptSizeOptions()
        {
            if (TranscriptSizeOptionsPanel == null)
            {
                return;
            }

            var uiFont = (FontFamily)Application.Current.Resources["RuUiFontFamily"];
            var muted = (Brush)Application.Current.Resources["RuMutedBrush"];
            var ink = (Brush)Application.Current.Resources["RuInkBrush"];
            var itemStyle = (Style)Application.Current.Resources["RuDropdownItemButtonStyle"];
            TranscriptSizeOptionsPanel.Children.Clear();
            var sizes = TranscriptSizePickerProjection.Sizes();
            for (int index = 0; index < sizes.Count; index++)
            {
                var size = sizes[index];
                // A live specimen: the "Aa" is set in the size itself, so the choice is
                // seen rather than read. Bottom-aligned so the captions share a baseline.
                var specimen = new StackPanel
                {
                    Spacing = 0,
                    MinWidth = 72,
                    VerticalAlignment = VerticalAlignment.Bottom,
                };
                specimen.Children.Add(new TextBlock
                {
                    Text = "Aa",
                    FontFamily = uiFont,
                    FontSize = size,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = ink,
                });
                specimen.Children.Add(new TextBlock
                {
                    Text = TranscriptSizePickerProjection.Label(size),
                    FontFamily = uiFont,
                    FontSize = AppearanceResources.ScaleFont(11),
                    Foreground = muted,
                });
                var option = new Button
                {
                    Content = specimen,
                    Tag = size,
                    Style = itemStyle,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                };
                AutomationProperties.SetAutomationId(option, TranscriptSizePickerProjection.OptionAutomationId(size));
                AutomationProperties.SetName(option, $"Conversation text size {TranscriptSizePickerProjection.Label(size)}");
                option.Click += OnTranscriptSizeOptionClick;
                Grid.SetColumn(option, index);
                TranscriptSizeOptionsPanel.Children.Add(option);
            }

            RefreshTranscriptSizeSpecimens();
        }

        private void OnTranscriptSizeOptionClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: double size })
            {
                return;
            }

            TranscriptTypography.Instance.MessageFontSize = size;
            _transcriptSize = TranscriptTypography.Instance.MessageFontSize;
            RefreshTranscriptSizeSpecimens();
        }

        /// <summary>
        /// Marks the chosen specimen with the same selected language the dropdowns use.
        /// </summary>
        private void RefreshTranscriptSizeSpecimens()
        {
            if (TranscriptSizeOptionsPanel == null) return;
            if (TranscriptSizePreview != null) TranscriptSizePreview.FontSize = _transcriptSize;
            var selectedBrush = (Brush)Application.Current.Resources["RuAccentSoftBrush"];
            var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            var accent = (Brush)Application.Current.Resources["RuAccentBrush"];
            var ink = (Brush)Application.Current.Resources["RuInkBrush"];
            foreach (var child in TranscriptSizeOptionsPanel.Children)
            {
                if (child is not Button { Tag: double size } option) continue;
                bool selected = Math.Abs(size - _transcriptSize) < 0.001;
                AutomationProperties.SetItemStatus(option, selected ? "Selected" : "Not selected");
                option.Background = selected ? selectedBrush : transparent;
                if (option.Content is StackPanel specimen
                    && specimen.Children.Count > 0
                    && specimen.Children[0] is TextBlock glyph)
                {
                    glyph.Foreground = selected ? accent : ink;
                }
            }
        }

        /// <summary>
        /// Gives the provider dropdown the whole height the window can spare.
        /// </summary>
        /// <remarks>
        /// The catalog is ~190 rows, so the picker is meant to be scrolled and searched;
        /// what it must never do is stop short. The declared height in the markup is only
        /// the floor used when the window cannot be measured.
        /// </remarks>
        private void OnProviderFlyoutOpening(object? sender, object e)
        {
            if (ProviderButton is null || ProviderListView is null)
            {
                return;
            }
            ViewModel.ProviderFilter = string.Empty;

            double available = double.PositiveInfinity;
            if (ProviderButton.XamlRoot?.Size is { Height: > 0 } root)
            {
                try
                {
                    var origin = ProviderButton.TransformToVisual(null)
                        .TransformPoint(new Windows.Foundation.Point(0, ProviderButton.ActualHeight));
                    available = root.Height - origin.Y;
                }
                catch (Exception ex)
                {
                    // The trigger can be detached mid-layout; keep the declared height.
                    GuiDiagnosticWriter.AppendTraceLine($"[Settings] Provider flyout sizing skipped: {ex.Message}");
                }
            }

            // Height, not just MaxHeight: the picker lives in a StackPanel, whose
            // unbounded measure would otherwise realize every row and paint none.
            double height = SettingsProviderPresenter.LayoutFor(available).Height;
            ProviderListView.MaxHeight = height;
            ProviderListView.Height = height;
        }

        private void OnProviderRowClicked(object sender, ItemClickEventArgs e) =>
            ViewModel.SelectProviderCommand.Execute(e.ClickedItem as ProviderRow);

        private void OnProviderPickerCommitted()
        {
            (ProviderButton.Flyout as Flyout)?.Hide();
            FocusProviderEditor();
        }

        private void OnAddLocalServerClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { Tag: string kind }) ViewModel.AddLocalServerCommand.Execute(kind);
        }

        private void OnThemeOptionClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: string tag }) return;
            ViewModel.SelectThemeCommand.Execute(tag);
            // A click on the segment already chosen must not leave it looking unchosen.
            RefreshThemeUI();
        }

        private void OnPresetOptionClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: string tag }) return;
            ViewModel.SelectPresetCommand.Execute(tag);
            // A click on the card already chosen must not leave it looking unchosen.
            RefreshPresetUI();
        }

        public void Dispose()
        {
            _updateLifetime.Cancel();
            StopUpdateAvailabilityChecks();
            _updateMonitor?.Dispose();
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.ProviderPickerCommitted -= OnProviderPickerCommitted;
            if (ProviderButton?.Flyout is Flyout providerFlyout)
            {
                providerFlyout.Opening -= OnProviderFlyoutOpening;
            }

            ViewModel.Dispose();
            DisposeOwnedProviderCatalogController();
            DisposeModelFallbackCatalogs();
        }

        /// <summary>
        /// Disposes the provider catalog controller when this view owns it. Async disposal
        /// never blocks the UI thread; a fault is only logged.
        /// </summary>
        private void DisposeOwnedProviderCatalogController()
        {
            if (_providerCatalogController is null)
            {
                return;
            }

            if (_ownsProviderCatalogController)
            {
                var controller = _providerCatalogController;
                GuiDiagnosticWriter.DisposeInBackground(controller, "[SettingsView] Catalog");
            }

            _providerCatalogController = null;
            _ownsProviderCatalogController = false;
        }
    }
}
