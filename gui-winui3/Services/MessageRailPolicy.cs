using System;
using System.Text;
using System.Text.RegularExpressions;

namespace RuApp.Services
{
    /// <summary>What a rail tick shows on hover: a one-line title and a short plain-text body.</summary>
    public readonly record struct MessageRailPreview(string Title, string Body);

    /// <summary>
    /// Geometry and text for the transcript's message rail. The transcript
    /// virtualizes, so unrealized rows have no trustworthy pixel position:
    /// ticks are spaced by message index, never by scroll geometry. A long
    /// transcript is not compressed; the rail draws only a rolling window of
    /// the newest messages up to the reader's viewport, at the normal pitch.
    /// Messages outside that window have no tick until they scroll into it.
    /// A wheel over the ticks scrolls the rail's own window through history;
    /// any transcript viewport change brings the window back to the reader.
    /// </summary>
    public static partial class MessageRailPolicy
    {
        public const double MaxPitch = 10;
        public const double MinPitch = 4;
        public const double RailWidth = 28;
        public const int WindowSize = 10;
        public const double WheelStep = 45;
        public const int TitleMaxLength = 120;
        public const int BodyMaxLength = 280;

        /// <summary>
        /// Ticks drawn for one window of <paramref name="messageCount"/> messages
        /// in <paramref name="height"/> pixels: one per message, at most
        /// <see cref="WindowSize"/>, and never more than fit at <see cref="MinPitch"/>.
        /// </summary>
        public static int TickCount(int messageCount, double height)
        {
            if (messageCount <= 0 || !double.IsFinite(height) || height <= 0) return 0;
            var fit = (int)Math.Floor(height / MinPitch);
            return Math.Max(1, Math.Min(messageCount, Math.Min(WindowSize, fit)));
        }

        public static double Pitch(int tickCount, double height)
        {
            if (tickCount <= 0 || !double.IsFinite(height) || height <= 0) return MaxPitch;
            return Math.Min(MaxPitch, height / tickCount);
        }

        /// <summary>
        /// The first message in the tick window. The window ends at the last
        /// visible message, so at the bottom it holds the newest messages and
        /// while scrolling up it follows the reader. Near the start of a long
        /// transcript it keeps a full window of the first messages; before any
        /// viewport is known it shows the newest window.
        /// </summary>
        public static int WindowStart(int messageCount, int tickCount, MessageRailSelection selection)
        {
            if (messageCount <= 0 || tickCount <= 0) return 0;
            tickCount = Math.Min(tickCount, messageCount);
            var last = selection.IsEmpty ? messageCount - 1 : Math.Clamp(selection.LastMessage, 0, messageCount - 1);
            var end = Math.Min(messageCount - 1, Math.Max(last, tickCount - 1));
            return end - tickCount + 1;
        }

        /// <summary>The message a tick stands for in the window; each tick is exactly one message.</summary>
        public static int MessageOfTick(int tick, int windowStart, int tickCount, int messageCount)
        {
            if (tickCount <= 0 || messageCount <= 0 || windowStart < 0 || tick < 0 || tick >= tickCount) return -1;
            var message = windowStart + tick;
            return message < messageCount ? message : -1;
        }

        /// <summary>The tick standing for <paramref name="message"/> in the window, or -1 when the message is outside it.</summary>
        public static int TickOfMessage(int message, int windowStart, int tickCount, int messageCount)
        {
            if (tickCount <= 0 || messageCount <= 0 || windowStart < 0 || message < 0 || message >= messageCount) return -1;
            var tick = message - windowStart;
            return tick >= 0 && tick < tickCount ? tick : -1;
        }

        /// <summary>The furthest the rail's tick content can scroll: its overflow past the window.</summary>
        public static double ScrollMaximum(int messageCount, int tickCount, double pitch)
        {
            if (messageCount <= 0 || tickCount <= 0 || !double.IsFinite(pitch) || pitch <= 0) return 0;
            return Math.Max(0, (messageCount - Math.Min(messageCount, tickCount)) * pitch);
        }

        /// <summary>
        /// Target offset of the rail's tick content for a mouse wheel over it.
        /// The offset is measured in rail pixels from the oldest message; one
        /// 120-unit notch scrolls <see cref="WheelStep"/> pixels, positive delta
        /// scrolls up to older messages, and the result is clamped to the
        /// content's range so the scroll can never leave the rail window empty.
        /// </summary>
        public static double ScrollOffset(double offset, int messageCount, int tickCount, double pitch, int wheelDelta)
        {
            if (messageCount <= 0 || tickCount <= 0 || !double.IsFinite(offset) || !double.IsFinite(pitch) || pitch <= 0 || wheelDelta == 0)
                return offset;
            var maximum = ScrollMaximum(messageCount, tickCount, pitch);
            return Math.Clamp(offset - wheelDelta / 120.0 * WheelStep, 0, maximum);
        }

        /// <summary>The tick nearest a pointer at <paramref name="y"/> on a rail whose ticks start at zero.</summary>
        public static int TickAt(double y, int tickCount, double pitch)
        {
            if (tickCount <= 0 || !double.IsFinite(y) || pitch <= 0) return -1;
            return Math.Clamp((int)Math.Floor(y / pitch), 0, tickCount - 1);
        }

        /// <summary>
        /// How far a tick sticks out. At rest every tick is the same length and
        /// the one in view is a little longer; hovering lifts the tick under the
        /// pointer most and tapers over its two neighbours on each side.
        /// </summary>
        public static double TickScale(int tick, int hoverTick, int currentTick)
        {
            var lift = hoverTick < 0 ? 1.0 : Math.Abs(tick - hoverTick) switch
            {
                0 => 2.5,
                1 => 1.75,
                2 => 1.3,
                _ => 1.0,
            };
            return tick == currentTick ? Math.Max(lift, 1.25) : lift;
        }

        /// <summary>
        /// The rail lives in the transcript's left gutter. It shows only while
        /// that gutter is wide enough to keep its ticks off the reading column.
        /// </summary>
        public static bool HasRoom(double hostWidth, double readingColumnMaxWidth, int messageCount)
            => messageCount >= 2 && double.IsFinite(hostWidth)
               && hostWidth >= readingColumnMaxWidth + 2 * (RailWidth + 12);

        /// <summary>Markdown-free title (first non-empty line) and body (the rest, flattened).</summary>
        public static MessageRailPreview Preview(string? content, bool isUser)
        {
            var lines = (content ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            string? title = null;
            var body = new StringBuilder();
            var inFence = false;
            foreach (var raw in lines)
            {
                if (raw.TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    inFence = !inFence;
                    continue;
                }

                var line = inFence ? raw.Trim() : StripMarkdown(raw);
                if (line.Length == 0) continue;
                if (title is null)
                {
                    title = line;
                    continue;
                }

                if (body.Length > 0) body.Append(' ');
                body.Append(line);
                if (body.Length > BodyMaxLength) break;
            }

            return new MessageRailPreview(
                Truncate(title ?? (isUser ? "Message" : "Working…"), TitleMaxLength),
                Truncate(body.ToString(), BodyMaxLength));
        }

        private static string StripMarkdown(string line)
        {
            var text = LeadingMarkerPattern().Replace(line.Trim(), string.Empty);
            text = ImagePattern().Replace(text, "$1");
            text = LinkPattern().Replace(text, "$1");
            text = EmphasisPattern().Replace(text, string.Empty);
            text = TableEdgePattern().Replace(text, " ");
            return WhitespacePattern().Replace(text, " ").Trim();
        }

        private static string Truncate(string text, int maxLength)
            => text.Length <= maxLength ? text : TextTruncation.TakeAtMost(text, maxLength - 1).TrimEnd() + "…";

        // Headings, quotes, bullets, numbered items and task boxes at the line start.
        [GeneratedRegex(@"^(?:#{1,6}\s+|>\s*|[-*+]\s+(?:\[[ xX]\]\s+)?|\d+[.)]\s+)+")]
        private static partial Regex LeadingMarkerPattern();

        [GeneratedRegex(@"!\[([^\]]*)\]\([^)]*\)")]
        private static partial Regex ImagePattern();

        [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")]
        private static partial Regex LinkPattern();

        [GeneratedRegex(@"\*\*|__|~~|`|(?<!\w)[*_](?=\S)|(?<=\S)[*_](?!\w)")]
        private static partial Regex EmphasisPattern();

        [GeneratedRegex(@"\s*\|\s*")]
        private static partial Regex TableEdgePattern();

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhitespacePattern();
    }
}
