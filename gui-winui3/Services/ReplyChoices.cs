using System.Globalization;
using System.Text;
using RuApp.Models;

namespace RuApp.Services;

/// <summary>
/// The suggested replies a model may offer in a <c>choices</c> fence (ADR 0065). The block is
/// untrusted text: it becomes buttons only when every line could be typed as an ordinary
/// message, so a click can never run a command or send something other than what it shows.
/// </summary>
public static class ReplyChoices
{
    public const int MaxChoices = 8;
    public const int MaxChoiceChars = 120;

    public static bool IsChoices(string? info) =>
        string.Equals(info?.Trim(), "choices", StringComparison.OrdinalIgnoreCase);

    /// <summary>The labels, or empty when the block is not a valid choice list and stays source.</summary>
    public static IReadOnlyList<string> Parse(string body)
    {
        var choices = new List<string>();
        foreach (var line in body.Split('\n'))
        {
            string label = line.Trim();
            if (label.StartsWith("- ", StringComparison.Ordinal) || label.StartsWith("* ", StringComparison.Ordinal))
            {
                label = label[2..].Trim();
            }

            if (label.Length == 0) continue;
            if (!IsSendable(label) || choices.Count == MaxChoices || choices.Contains(label, StringComparer.Ordinal))
            {
                return [];
            }

            choices.Add(label);
        }

        return choices;
    }

    // A leading marker is a command or a mention in the composer; an invisible or
    // direction-changing character would let the button read differently from what it sends.
    private static bool IsSendable(string label) =>
        label.Length <= MaxChoiceChars
        && label[0] is not ('/' or '!' or '@' or '#')
        && label.EnumerateRunes().All(rune => Rune.GetUnicodeCategory(rune) is not
            (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse
                or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate));

    /// <summary>A reply's choices close once any message of the user's follows it.</summary>
    public static void CloseAnswered(IReadOnlyList<ChatMessageItem> messages)
    {
        bool followed = false;
        for (int index = messages.Count - 1; index >= 0; index--)
        {
            if (messages[index].Role == "user") followed = true;
            else messages[index].FollowedByUser = followed;
        }
    }
}
