namespace RuApp.Services;

/// <summary>
/// Whether a newly arrived question may take the keyboard. The card arrives
/// while a run is parked, which is also when the user types a steer into the
/// composer. Stealing focus mid-steer sends the following keystrokes (Escape
/// included, and the panel swallows Escape) into the answer box instead, so
/// the composer keeps the keyboard while it holds text being typed. The card
/// still appears and its polite live region announces the question; the user
/// tabs or clicks over when ready. Every other state focuses the answer box,
/// which is where a question is answered.
/// </summary>
internal static class QuestionFocusPolicy
{
    public static bool ShouldFocusAnswer(bool composerFocused, string? composerText) =>
        !(composerFocused && !string.IsNullOrWhiteSpace(composerText));
}
