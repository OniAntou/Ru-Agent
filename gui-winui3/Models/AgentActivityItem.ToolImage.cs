using Microsoft.UI.Xaml.Media.Imaging;
using RuAgent.Client;
using RuAgent.Protocol.Harness;

namespace RuApp.Models;

/// <summary>
/// The image a tool returned: a workspace image the agent read, a browser screenshot, or a
/// computer screenshot. The activity frame only names the stored payload; the bytes are read
/// through the run's payload route when the row is shown, decoded once to a thumbnail card,
/// and never kept whole (opening the full image reads them again).
/// </summary>
public sealed partial class AgentActivityItem
{
    private string? _imagePayloadId;
    private BitmapImage? _toolImagePreview;
    private bool _toolImageLoading;
    private bool _toolImageUnavailable;
    private bool _toolImageCompact;
    private int _toolImageWidth;
    private int _toolImageHeight;
    private int _toolImageByteCount;

    /// <summary>
    /// The stored image payload a completed tool row names; null when the row carries no image.
    /// </summary>
    /// <remarks>
    /// Kept internal like <see cref="ReasoningPayloadId"/>: the id is an opaque reference the
    /// view uses to read the payload, not row content for the public presentation surface.
    /// </remarks>
    internal string? ImagePayloadId
    {
        get => _imagePayloadId;
        private set
        {
            if (SetProperty(ref _imagePayloadId, value))
            {
                NotifyToolImageChanged();
            }
        }
    }

    /// <summary>Whether the row has a stored image to show at all.</summary>
    public bool HasToolImage => _imagePayloadId is { Length: > 0 };

    /// <summary>
    /// Whether the row draws the picture card. A read that finally failed keeps the card and
    /// says so (with a Retry), so a missing or unreadable payload never breaks the feed and
    /// never makes a picture vanish without a word.
    /// </summary>
    public bool ShowToolImageCard => HasToolImage;

    /// <summary>The read ran out of retries or the bytes were not an image.</summary>
    public bool IsToolImageFailed => _toolImageUnavailable;

    /// <summary>Whether the empty frame offers Retry: only after a final failure.</summary>
    public bool ShowToolImageRetry => _toolImageUnavailable;

    /// <summary>
    /// Whether the card draws as one compact line. The grouper sets it for the older
    /// screenshots of a long run, so a computer-use run reads as a strip, not a wall of frames.
    /// </summary>
    public bool IsToolImageCompact => _toolImageCompact;

    /// <summary>Whether the card draws at full card size.</summary>
    public bool IsToolImageExpanded => !_toolImageCompact;

    internal void SetToolImageCompact(bool compact)
    {
        if (_toolImageCompact == compact)
        {
            return;
        }

        _toolImageCompact = compact;
        OnPropertyChanged(nameof(IsToolImageCompact));
        OnPropertyChanged(nameof(IsToolImageExpanded));
    }

    /// <summary>Whether this row's picture is a screenshot of a screen or a page (not a read file).</summary>
    internal bool IsToolImageScreenshot =>
        Kind == AgentActivityKind.Computer
        || (Kind == AgentActivityKind.Web && string.Equals(ToolDisplay, "Browser", StringComparison.Ordinal));

    /// <summary>Whether the card is waiting for its thumbnail; the frame says so.</summary>
    public bool IsToolImageLoading => _toolImageLoading;

    /// <summary>The decoded card thumbnail, or null while it loads or after it could not be read.</summary>
    public BitmapImage? ToolImagePreview => _toolImagePreview;

    /// <summary>What the card calls the image, with its size once the image is known.</summary>
    public string ToolImageCaption =>
        FormatToolImageCaption(Kind, ToolDisplay, _toolImageWidth, _toolImageHeight, _toolImageByteCount);

    /// <summary>The line inside the empty frame while the thumbnail loads or after it failed.</summary>
    public string ToolImageStatusText => FormatToolImageStatus(
        FormatToolImageLabel(Kind, ToolDisplay), _toolImageLoading, _toolImageUnavailable);

    /// <summary>
    /// What assistive technology reads for the card's button: the image's real kind and the
    /// action, so a read file is not announced as a screenshot.
    /// </summary>
    public string ToolImageOpenAutomationName =>
        _toolImageUnavailable
            ? $"{FormatToolImageLabel(Kind, ToolDisplay)}, could not be loaded"
            : $"{FormatToolImageLabel(Kind, ToolDisplay)}, open full size";

    /// <summary>
    /// Applies the image the frame names. Only a completed frame carries one, and a later
    /// frame may omit it: a known id is never forgotten (the same rule as the reasoning
    /// payload), because losing it would drop a card whose payload is still stored.
    /// </summary>
    internal void ApplyToolImageFrame(AgentActivityModel activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        if (activity.ImagePayloadId is { Length: > 0 } imagePayloadId)
        {
            ImagePayloadId = imagePayloadId;
        }
    }

    /// <summary>Marks the thumbnail read as running, so the empty frame can say what it waits for.</summary>
    internal void MarkToolImageLoading()
    {
        if (_toolImageLoading)
        {
            return;
        }

        _toolImageLoading = true;
        NotifyToolImageChanged();
    }

    /// <summary>Applies the decoded thumbnail and the image's own pixel size.</summary>
    internal void SetToolImagePreview(BitmapImage image, int width, int height, int byteCount)
    {
        ArgumentNullException.ThrowIfNull(image);
        _toolImagePreview = image;
        _toolImageWidth = width;
        _toolImageHeight = height;
        _toolImageByteCount = byteCount;
        _toolImageLoading = false;
        _toolImageUnavailable = false;
        NotifyToolImageChanged();
    }

    /// <summary>
    /// The payload could not be read or decoded within the retry budget: the card says so and
    /// offers Retry. The row keeps its own words either way.
    /// </summary>
    internal void MarkToolImageUnavailable()
    {
        if (_toolImageUnavailable)
        {
            return;
        }

        _toolImageUnavailable = true;
        _toolImageLoading = false;
        NotifyToolImageChanged();
    }

    /// <summary>
    /// The reader asked to try again after a final failure: the card goes back to waiting so the
    /// view can start a new read with a fresh retry budget.
    /// </summary>
    internal void ResetToolImageFailure()
    {
        if (!_toolImageUnavailable)
        {
            return;
        }

        _toolImageUnavailable = false;
        NotifyToolImageChanged();
    }

    /// <summary>
    /// The caption a card would show. Pure and internal so the wording and the size tail can
    /// be asserted without a WinUI bitmap (the test host does not activate WinUI).
    /// </summary>
    internal static string FormatToolImageCaption(
        AgentActivityKind kind, string? toolDisplay, int width, int height, int byteCount)
    {
        return FormatToolImageCaption(FormatToolImageLabel(kind, toolDisplay), width, height, byteCount);
    }

    /// <summary>The same caption from a label already chosen: the viewer knows the label, not the kind.</summary>
    internal static string FormatToolImageCaption(string caption, int width, int height, int byteCount)
    {
        if (width <= 0 || height <= 0 || byteCount <= 0)
        {
            return caption;
        }

        // The size is the encoded image's size; a sub-kilobyte image still reads as 1 KB.
        return $"{caption} · {width}×{height} · {Math.Max(1, byteCount / 1024)} KB";
    }

    /// <summary>What the image is: a page screenshot, a screen screenshot, or a plain image.</summary>
    internal static string FormatToolImageLabel(AgentActivityKind kind, string? toolDisplay) => kind switch
    {
        // The browser tool is the one web action that produces a picture of a page.
        AgentActivityKind.Web when string.Equals(toolDisplay, "Browser", StringComparison.Ordinal)
            => "Browser screenshot",
        AgentActivityKind.Computer => "Computer screenshot",
        _ => "Image",
    };

    /// <summary>The line inside the frame: loading, failed, or nothing.</summary>
    internal static string FormatToolImageStatus(string label, bool loading, bool failed)
    {
        if (failed)
        {
            return $"Couldn’t load {label.ToLowerInvariant()}";
        }

        return loading ? $"Loading {label.ToLowerInvariant()}…" : string.Empty;
    }

    private void NotifyToolImageChanged()
    {
        OnPropertyChanged(nameof(HasToolImage));
        OnPropertyChanged(nameof(ShowToolImageCard));
        OnPropertyChanged(nameof(IsToolImageLoading));
        OnPropertyChanged(nameof(ToolImagePreview));
        OnPropertyChanged(nameof(ToolImageCaption));
        OnPropertyChanged(nameof(ToolImageStatusText));
        OnPropertyChanged(nameof(IsToolImageFailed));
        OnPropertyChanged(nameof(ShowToolImageRetry));
        OnPropertyChanged(nameof(ToolImageOpenAutomationName));
    }
}
