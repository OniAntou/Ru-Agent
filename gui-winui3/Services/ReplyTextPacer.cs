namespace RuApp.Services;

/// <summary>
/// How much of a streaming reply to show on the next render. Providers deliver text in
/// bursts; showing each burst whole makes the reply stall and jump, so the shown length
/// walks toward the received length instead.
/// </summary>
internal static class ReplyTextPacer
{
    private const int MinimumStep = 3;
    private const int WordReach = 12;

    /// <summary>
    /// The length to show next, given <paramref name="shown"/> characters on screen. A fifth
    /// of the backlog, so a large burst catches up quickly, ended on a word where one is near.
    /// </summary>
    public static int Next(string target, int shown)
    {
        int end = shown + Math.Max(MinimumStep, (target.Length - shown + 4) / 5);
        if (end >= target.Length) return target.Length;
        for (int ahead = 0; ahead < WordReach && end + ahead < target.Length; ahead++)
        {
            if (char.IsWhiteSpace(target[end + ahead])) return end + ahead;
        }

        return char.IsHighSurrogate(target[end - 1]) ? end + 1 : end;
    }
}
