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
    /// Whether the row draws the picture card. A read that finally failed hides the card and
    /// leaves the row's own words, so a missing or unreadable payload never breaks the feed.
    /// </summary>
    public bool ShowToolImageCard => HasToolImage && !_toolImageUnavailable;

    /// <summary>Whether the card is waiting for its thumbnail; the frame says so.</summary>
    public bool IsToolImageLoading => _toolImageLoading;

    /// <summary>The decoded card thumbnail, or null while it loads or after it could not be read.</summary>
    public BitmapImage? ToolImagePreview => _toolImagePreview;

    /// <summary>What the card calls the image, with its size once the image is known.</summary>
    public string ToolImageCaption =>
        FormatToolImageCaption(Kind, ToolDisplay, _toolImageWidth, _toolImageHeight, _toolImageByteCount);

    /// <summary>The line inside the empty frame while the thumbnail loads.</summary>
    public string ToolImageStatusText => _toolImageLoading ? "Loading screenshot…" : string.Empty;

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
    /// The payload could not be read or decoded within the retry budget: hide the card and
    /// keep the row's text. The row is still a tool row, it just has nothing to show.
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
    /// The caption a card would show. Pure and internal so the wording and the size tail can
    /// be asserted without a WinUI bitmap (the test host does not activate WinUI).
    /// </summary>
    internal static string FormatToolImageCaption(
        AgentActivityKind kind, string? toolDisplay, int width, int height, int byteCount)
    {
        var caption = kind switch
        {
            // The browser tool is the one web action that produces a picture of a page.
            AgentActivityKind.Web when string.Equals(toolDisplay, "Browser", StringComparison.Ordinal)
                => "Browser screenshot",
            AgentActivityKind.Computer => "Computer screenshot",
            _ => "Image",
        };
        if (width <= 0 || height <= 0 || byteCount <= 0)
        {
            return caption;
        }

        // The size is the encoded image's size; a sub-kilobyte image still reads as 1 KB.
        return $"{caption} · {width}×{height} · {Math.Max(1, byteCount / 1024)} KB";
    }

    private void NotifyToolImageChanged()
    {
        OnPropertyChanged(nameof(HasToolImage));
        OnPropertyChanged(nameof(ShowToolImageCard));
        OnPropertyChanged(nameof(IsToolImageLoading));
        OnPropertyChanged(nameof(ToolImagePreview));
        OnPropertyChanged(nameof(ToolImageCaption));
        OnPropertyChanged(nameof(ToolImageStatusText));
    }
}
