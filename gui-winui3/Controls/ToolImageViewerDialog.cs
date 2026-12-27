using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using RuApp.Models;
using RuApp.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.System;

namespace RuApp.Controls;

/// <summary>One image the viewer can show: its label and where its stored bytes are read from.</summary>
internal sealed record ToolImageViewerEntry(string Label, string RunId, string PayloadId);

/// <summary>
/// The viewer a tool image opens in: sized to the window, with fit / actual size and zoom,
/// Copy, Save as and Left/Right to step through the message's other images.
/// </summary>
/// <remarks>
/// Only the image on screen is held: stepping reads the next payload and drops the last one,
/// so a run of forty screenshots never sits decoded in memory at once. Reads are cancelled
/// when the reader steps again or closes the dialog. Trace lines carry an exception type,
/// never bytes, payload ids or paths.
/// </remarks>
internal sealed class ToolImageViewerDialog
{
    private readonly IReadOnlyList<ToolImageViewerEntry> _entries;
    private readonly Func<ToolImageViewerEntry, CancellationToken, Task<byte[]?>> _read;
    private readonly Action<string> _trace;
    private readonly ToolImageViewerState _state;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly double _viewWidth;
    private readonly double _viewHeight;

    private readonly ContentDialog _dialog;
    private readonly ScrollViewer _scroll;
    private readonly Image _image;
    private readonly TextBlock _status;
    private readonly TextBlock _counter;
    private readonly TextBlock _feedback;
    private readonly Button _previous;
    private readonly Button _next;
    private readonly Button _fit;
    private readonly Button _actual;
    private readonly Button _zoomIn;
    private readonly Button _zoomOut;
    private readonly Button _copy;
    private readonly Button _save;

    private CancellationTokenSource? _load;
    private byte[]? _bytes;

    internal ToolImageViewerDialog(
        XamlRoot xamlRoot,
        IReadOnlyList<ToolImageViewerEntry> entries,
        int startIndex,
        Func<ToolImageViewerEntry, CancellationToken, Task<byte[]?>> read,
        Action<string> trace)
    {
        ArgumentNullException.ThrowIfNull(xamlRoot);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(trace);
        _entries = entries;
        _read = read;
        _trace = trace;
        _state = new ToolImageViewerState(entries.Count, startIndex);

        // A ContentDialog draws inside the window with a default 548 px content cap. The viewer
        // takes most of the window instead, within sane bounds on very large screens.
        var window = xamlRoot.Size;
        var dialogWidth = Math.Clamp(window.Width * 0.9, 480, 1500);
        var dialogHeight = Math.Clamp(window.Height * 0.9, 360, 1000);
        _viewWidth = dialogWidth - 48;
        _viewHeight = dialogHeight - 190;

        _image = new Image
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAccessibilityView(_image, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        _scroll = new ScrollViewer
        {
            Content = _image,
            ZoomMode = ZoomMode.Enabled,
            MinZoomFactor = (float)ToolImageViewerState.MinimumZoom,
            MaxZoomFactor = (float)ToolImageViewerState.MaximumZoom,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollMode = ScrollMode.Auto,
            Width = _viewWidth,
            Height = _viewHeight,
            Background = (Brush)Application.Current.Resources["RuCanvasBrush"],
        };
        _status = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["RuMutedBrush"],
            IsHitTestVisible = false,
        };
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);

        _previous = IconButton("", "Previous image", () => Step(forward: false));
        _next = IconButton("", "Next image", () => Step(forward: true));
        _counter = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["RuMutedBrush"],
        };
        _fit = TextButton("Fit", "Fit the image to the window", () => SetFit(true));
        _actual = TextButton("100%", "Show the image at its own size", () => SetFit(false));
        _zoomOut = IconButton("", "Zoom out", () => Zoom(zoomIn: false));
        _zoomIn = IconButton("", "Zoom in", () => Zoom(zoomIn: true));
        _copy = TextButton("Copy", "Copy the image", () => _ = CopyAsync());
        _save = TextButton("Save as…", "Save the image to a file", () => _ = SaveAsync());
        _feedback = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["RuMutedBrush"],
        };
        AutomationProperties.SetLiveSetting(_feedback, AutomationLiveSetting.Polite);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (_state.Count > 1)
        {
            toolbar.Children.Add(_previous);
            toolbar.Children.Add(_counter);
            toolbar.Children.Add(_next);
            toolbar.Children.Add(new Border { Width = 12 });
        }

        foreach (var control in new UIElement[] { _fit, _actual, _zoomOut, _zoomIn, _copy, _save, _feedback })
        {
            toolbar.Children.Add(control);
        }

        var stage = new Grid();
        stage.Children.Add(_scroll);
        stage.Children.Add(_status);
        var root = new StackPanel { Spacing = 10, Width = _viewWidth };
        root.Children.Add(toolbar);
        root.Children.Add(stage);

        _dialog = new ContentDialog
        {
            Title = _entries[_state.Index].Label,
            Content = root,
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot,
        };
        _dialog.Resources["ContentDialogMaxWidth"] = dialogWidth;
        _dialog.Resources["ContentDialogMaxHeight"] = dialogHeight;
        _dialog.PreviewKeyDown += OnPreviewKeyDown;
        _dialog.Closed += (_, _) => Release();
    }

    /// <summary>Opens the viewer in the app's single dialog slot and returns when it is closed.</summary>
    internal async Task OpenAsync()
    {
        UpdateChrome();
        _ = LoadCurrentAsync();
        try
        {
            await ContentDialogGate.ShowAsync(_dialog);
        }
        finally
        {
            Release();
        }
    }

    private void Release()
    {
        // Cancelling is idempotent; the first call frees the held bytes and stream.
        if (!_lifetime.IsCancellationRequested)
        {
            _lifetime.Cancel();
        }

        _load?.Cancel();
        _bytes = null;
        _image.Source = null;
    }

    private async Task LoadCurrentAsync()
    {
        _load?.Cancel();
        var load = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _load = load;
        var token = load.Token;
        var entry = _entries[_state.Index];

        _bytes = null;
        _image.Source = null;
        _feedback.Text = string.Empty;
        _status.Text = $"Loading {entry.Label.ToLowerInvariant()}…";
        UpdateChrome();
        try
        {
            var bytes = await _read(entry, token);
            var bitmap = bytes is null ? null : await DecodeAsync(bytes);
            token.ThrowIfCancellationRequested();
            if (bytes is null || bitmap is null)
            {
                _status.Text = $"Couldn’t load {entry.Label.ToLowerInvariant()}";
                _dialog.Title = entry.Label;
                UpdateChrome();
                return;
            }

            _bytes = bytes;
            _image.Source = bitmap;
            _status.Text = string.Empty;
            _dialog.Title = AgentActivityItem.FormatToolImageCaption(
                entry.Label, bitmap.PixelWidth, bitmap.PixelHeight, bytes.Length);
            ApplyFit();
            UpdateChrome();
        }
        catch (OperationCanceledException)
        {
            // The reader stepped on or closed the viewer: nothing to show, nothing to say.
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _trace($"[ToolImageViewer] load failed: {error.GetType().Name}");
            _status.Text = $"Couldn’t load {entry.Label.ToLowerInvariant()}";
            UpdateChrome();
        }
    }

    private static async Task<BitmapImage?> DecodeAsync(byte[] bytes)
    {
        try
        {
            var bitmap = new BitmapImage();
            using var source = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(source.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
            }

            source.Seek(0);
            await bitmap.SetSourceAsync(source);
            return bitmap;
        }
        catch (Exception error) when (error is FormatException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            return null;
        }
    }

    private void Step(bool forward)
    {
        if (forward ? _state.Next() : _state.Previous())
        {
            _ = LoadCurrentAsync();
        }
    }

    private void SetFit(bool fit)
    {
        if (fit)
        {
            _state.Fit();
        }
        else
        {
            _state.ActualSize();
        }

        ApplyFit();
        UpdateChrome();
    }

    /// <summary>
    /// Fit draws the image no larger than the viewport (never upscaled); 100% draws it at its
    /// own pixel size inside the scroll area. Either way the zoom restarts at 1.
    /// </summary>
    private void ApplyFit()
    {
        if (_state.FitToWindow)
        {
            _image.Stretch = Stretch.Uniform;
            _image.MaxWidth = _viewWidth;
            _image.MaxHeight = _viewHeight;
        }
        else
        {
            _image.Stretch = Stretch.None;
            _image.MaxWidth = double.PositiveInfinity;
            _image.MaxHeight = double.PositiveInfinity;
        }

        _scroll.ChangeView(0, 0, 1f, disableAnimation: true);
    }

    private void Zoom(bool zoomIn)
    {
        var next = ToolImageViewerState.NextZoom(_scroll.ZoomFactor, zoomIn);
        _scroll.ChangeView(null, null, (float)next);
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Left and Right scroll a zoomed or 100% image, so they step only while it is fitted.
        if (!_state.FitToWindow || _scroll.ZoomFactor > 1.001f)
        {
            return;
        }

        if (e.Key == VirtualKey.Left)
        {
            Step(forward: false);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Right)
        {
            Step(forward: true);
            e.Handled = true;
        }
    }

    private async Task CopyAsync()
    {
        if (_bytes is not { } bytes || _lifetime.IsCancellationRequested)
        {
            return;
        }

        var stream = new InMemoryRandomAccessStream();
        // SetContent hands the stream to the clipboard. Until Flush has rendered it into
        // the OS clipboard, the stream must stay readable; after Flush it is ours to free.
        bool disposeStream = true;
        try
        {
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
            }

            // The viewer may close while the bytes are being written. A copy that finishes
            // after Release must not touch the clipboard or the closed dialog's controls.
            _lifetime.Token.ThrowIfCancellationRequested();
            stream.Seek(0);
            var package = new DataPackage();
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            Clipboard.SetContent(package);
            disposeStream = false;
            // The clipboard renders on demand. Flush asks the OS to take the rendered
            // bitmap now, so a later paste does not depend on this process's stream.
            Clipboard.Flush();
            disposeStream = true;
            _feedback.Text = "Copied.";
        }
        catch (OperationCanceledException)
        {
            // Closed while copying: the clipboard is untouched and there is nothing to say.
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The clipboard can be held open by another process.
            _trace($"[ToolImageViewer] copy failed: {error.GetType().Name}");
            _feedback.Text = "Couldn’t copy the image.";
        }
        finally
        {
            if (disposeStream) stream.Dispose();
        }
    }

    private async Task SaveAsync()
    {
        if (_bytes is not { } bytes || MainWindow.Instance is null)
        {
            return;
        }

        try
        {
            var suggested = ToolImageFormat.SuggestFileName(_entries[_state.Index].Label, bytes);
            var extension = System.IO.Path.GetExtension(suggested);
            var picker = new Windows.Storage.Pickers.FileSavePicker
            {
                SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(suggested),
            };
            picker.FileTypeChoices.Add("Image", new List<string> { extension });
            WinRT.Interop.InitializeWithWindow.Initialize(
                picker, WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.Instance));
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
            _feedback.Text = "Saved.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _trace($"[ToolImageViewer] save failed: {error.GetType().Name}");
            _feedback.Text = "Couldn’t save the image.";
        }
    }

    private void UpdateChrome()
    {
        _counter.Text = _state.CounterText;
        _previous.IsEnabled = _state.CanGoPrevious;
        _next.IsEnabled = _state.CanGoNext;
        var hasImage = _bytes is not null;
        _fit.IsEnabled = hasImage && !_state.FitToWindow;
        _actual.IsEnabled = hasImage && _state.FitToWindow;
        _zoomIn.IsEnabled = hasImage;
        _zoomOut.IsEnabled = hasImage;
        _copy.IsEnabled = hasImage;
        _save.IsEnabled = hasImage;
    }

    private static Button IconButton(string glyph, string name, Action click)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = AppearanceResources.ScaleFont(14) },
            Padding = new Thickness(10, 6, 10, 6),
        };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private static Button TextButton(string text, string name, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 6, 12, 6) };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => click();
        return button;
    }
}
