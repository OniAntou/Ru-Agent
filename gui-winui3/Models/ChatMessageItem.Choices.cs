namespace RuApp.Models;

public partial class ChatMessageItem
{
    private bool _followedByUser;
    private bool _choiceSent;

    /// <summary>Whether this reply's suggested replies can still be clicked (ADR 0065).</summary>
    public bool ChoicesOpen => !_followedByUser && !_choiceSent;

    public bool FollowedByUser
    {
        set
        {
            if (_followedByUser == value) return;
            _followedByUser = value;
            PublishChoices();
        }
    }

    /// <summary>Set while a clicked reply is on its way, including one waiting in the queue.</summary>
    public bool ChoiceSent
    {
        set
        {
            if (_choiceSent == value) return;
            _choiceSent = value;
            PublishChoices();
        }
    }

    private void PublishChoices()
    {
        OnPropertyChanged(nameof(ChoicesOpen));
        ApplyChoices(Segments);
    }

    private void ApplyChoices(System.Collections.IEnumerable? segments)
    {
        if (segments is null) return;
        foreach (var segment in segments)
        {
            if (segment is TextSegment text) text.ChoicesOpen = ChoicesOpen;
        }
    }
}
