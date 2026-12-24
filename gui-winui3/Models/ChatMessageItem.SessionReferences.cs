using RuApp.Services;

namespace RuApp.Models;

public partial class ChatMessageItem
{
    private IReadOnlyList<SessionReferencePresentationSpan> _sessionReferences = [];

    /// <summary>Readable reference titles inside this user message, for styled inline links in the bubble.</summary>
    public IReadOnlyList<SessionReferencePresentationSpan> SessionReferences
    {
        get => _sessionReferences;
        set
        {
            if (SetProperty(ref _sessionReferences, value ?? []))
                OnPropertyChanged(nameof(StyledContent));
        }
    }

    /// <summary>The bubble's markdown source: plain content with each reference title as a chat link.</summary>
    public string StyledContent => SessionReferenceDisplay.BubbleMarkdown(Content, SessionReferences);
}
