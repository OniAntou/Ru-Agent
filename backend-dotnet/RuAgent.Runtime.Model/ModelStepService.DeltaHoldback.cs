using System.Diagnostics;
using System.Text;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Protocol;

namespace RuAgent.Runtime.Model;

public sealed partial class ModelStepService
{
    private sealed class DeltaHoldback
    {
        private const string ToolCallOpenTag = "<tool_call>";
        private const string ToolCallCloseTag = "</tool_call>";
        private const int TagOverlapChars = 10;
        private static readonly string[] ToolEnvelopeKeys = ["tool_id", "tool_version", "arguments"];

        private readonly Func<string, ValueTask>? _sink;
        private readonly List<string> _held = [];
        private bool _decided;
        private bool _structured;
        private long _bytes;
        private string _tail = string.Empty;
        private bool _tailActive;
        private string _recent = string.Empty;

        private enum PrefixShape
        {
            // Not enough text has arrived to tell prose from a tool envelope.
            Ambiguous,

            // The opening bytes can only be an ordinary chat answer or code block.
            Prose,

            // The opening bytes can still be a hand-written tool call; hold it whole.
            ToolCandidate,
        }

        public DeltaHoldback(Func<string, ValueTask>? sink)
        {
            _sink = sink;
        }

        public async ValueTask ForwardAsync(string delta)
        {
            if (_sink is null || delta.Length == 0)
            {
                return;
            }

            _bytes += Encoding.UTF8.GetByteCount(delta);
            if (_bytes > 1_000_000)
            {
                throw new ModelStepException("protocol_failure", retryable: false);
            }

            if (_decided)
            {
                var overlap = _recent;
                _recent = TailOverlap(_recent + delta);
                if (!_structured)
                {
                    await ForwardProseAsync(delta, overlap).ConfigureAwait(false);
                }

                return;
            }

            _held.Add(delta);
            if (_structured)
            {
                // A tool-keyed candidate stays hidden until end-of-step validation.
                // Do not re-concatenate it per chunk: long argument streams arrive in
                // many small deltas and would otherwise copy the whole prefix each time.
                return;
            }

            var combined = string.Concat(_held);
            var trimmed = combined.TrimStart();
            if (trimmed.Length == 0)
            {
                return;
            }

            switch (ClassifyPrefix(trimmed))
            {
                case PrefixShape.Ambiguous:
                    return;
                case PrefixShape.ToolCandidate:
                    _structured = true;
                    return;
                case PrefixShape.Prose:
                    _decided = true;
                    _recent = TailOverlap(combined);
                    await ReleaseDecidedPrefixAsync(combined).ConfigureAwait(false);
                    _held.Clear();
                    return;
            }
        }

        /// <summary>
        /// Classifies the opening bytes once enough have arrived. Ordinary JSON answers,
        /// arrays and language-tagged code fences stream immediately; only shapes that
        /// can actually become a tool envelope wait for end-of-step validation.
        /// </summary>
        private static PrefixShape ClassifyPrefix(string candidate)
        {
            var first = candidate[0];
            if (first == '<')
            {
                var overlap = Math.Min(candidate.Length, ToolCallOpenTag.Length);
                if (!candidate.AsSpan(0, overlap).Equals(ToolCallOpenTag.AsSpan(0, overlap), StringComparison.OrdinalIgnoreCase))
                {
                    return PrefixShape.Prose;
                }

                return candidate.Length < ToolCallOpenTag.Length
                    ? PrefixShape.Ambiguous
                    : PrefixShape.ToolCandidate;
            }

            if (first == '`')
            {
                return ClassifyBacktickPrefix(candidate);
            }

            if (first == '{')
            {
                return ClassifyJsonObjectPrefix(candidate, 0);
            }

            // A JSON array cannot be a tool selection envelope. Tool-keyed JSON objects
            // are held whole below.
            return PrefixShape.Prose;
        }

        private static PrefixShape ClassifyBacktickPrefix(string candidate)
        {
            var backticks = 0;
            while (backticks < candidate.Length && candidate[backticks] == '`')
            {
                backticks++;
            }

            if (backticks < 3)
            {
                // One or two backticks may start inline code once a non-backtick follows,
                // but could still become a fence while only backticks have arrived.
                return backticks == candidate.Length ? PrefixShape.Ambiguous : PrefixShape.Prose;
            }

            // ModelToolSelectionParser.NormalizeCandidate unwraps only a fence whose
            // header is exactly ```, ```json or ```JSON. Any other language or longer
            // backtick run is ordinary Markdown code and can stream immediately.
            if (backticks > 3)
            {
                return PrefixShape.Prose;
            }

            var newline = candidate.IndexOf('\n');
            if (newline < 0)
            {
                var headerSoFar = candidate.TrimEnd();
                if (headerSoFar == "```"
                    || "```json".StartsWith(headerSoFar, StringComparison.Ordinal)
                    || "```JSON".StartsWith(headerSoFar, StringComparison.Ordinal))
                {
                    return PrefixShape.Ambiguous;
                }

                return PrefixShape.Prose;
            }

            var header = candidate[..newline].Trim();
            if (header is not ("```" or "```json" or "```JSON"))
            {
                return PrefixShape.Prose;
            }

            var inner = newline + 1;
            while (inner < candidate.Length && char.IsWhiteSpace(candidate[inner]))
            {
                inner++;
            }

            if (inner >= candidate.Length)
            {
                return PrefixShape.Ambiguous;
            }

            // NormalizeCandidate unwraps a bare or json fence only when its first
            // non-whitespace content is { or [. Anything else keeps the opening
            // backtick and is therefore ordinary visible Markdown.
            return candidate[inner] == '{'
                ? ClassifyJsonObjectPrefix(candidate, inner)
                : PrefixShape.Prose;
        }

        private static PrefixShape ClassifyJsonObjectPrefix(string candidate, int objectStart)
        {
            var index = objectStart + 1;
            while (index < candidate.Length && char.IsWhiteSpace(candidate[index]))
            {
                index++;
            }

            if (index >= candidate.Length)
            {
                return PrefixShape.Ambiguous;
            }

            if (candidate[index] == '}')
            {
                // An empty object has no tool fields and is an ordinary JSON answer.
                return PrefixShape.Prose;
            }

            if (candidate[index] != '"')
            {
                // Unrecognized JSON start; keep it held rather than risking raw envelope bytes.
                return PrefixShape.ToolCandidate;
            }

            var nameStart = index + 1;
            index = nameStart;
            while (index < candidate.Length)
            {
                var c = candidate[index];
                if (c == '\\')
                {
                    // An escaped property name can spell a tool key; only end-of-step
                    // validation can decide it.
                    return PrefixShape.ToolCandidate;
                }

                if (c == '"')
                {
                    return IsToolEnvelopeKey(candidate.AsSpan(nameStart, index - nameStart))
                        ? PrefixShape.ToolCandidate
                        : PrefixShape.Prose;
                }

                if (c < 0x20)
                {
                    return PrefixShape.ToolCandidate;
                }

                // Once the partial property name cannot prefix any tool key, a later
                // key cannot make this object a tool envelope; release without waiting
                // for the rest of the value.
                if (!IsToolEnvelopeKeyPrefix(candidate.AsSpan(nameStart, index - nameStart + 1)))
                {
                    return PrefixShape.Prose;
                }

                index++;
            }

            return PrefixShape.Ambiguous;
        }

        private static bool IsToolEnvelopeKey(ReadOnlySpan<char> name)
        {
            foreach (var key in ToolEnvelopeKeys)
            {
                if (name.Equals(key.AsSpan(), StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsToolEnvelopeKeyPrefix(ReadOnlySpan<char> prefix)
        {
            foreach (var key in ToolEnvelopeKeys)
            {
                if (key.AsSpan().StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private async ValueTask ReleaseDecidedPrefixAsync(string combined)
        {
            var tagAt = combined.IndexOf(ToolCallOpenTag, StringComparison.OrdinalIgnoreCase);
            if (tagAt < 0)
            {
                foreach (var held in _held)
                {
                    await _sink!(held).ConfigureAwait(false);
                }

                return;
            }

            // Prose arrived together with a later tool-call candidate in one
            // chunk: show only the prose, hold the candidate for end-of-step
            // validation like the streaming path does.
            if (tagAt > 0)
            {
                await _sink!(combined[..tagAt]).ConfigureAwait(false);
            }

            _tail = combined[tagAt..];
            _tailActive = true;
        }

        public async ValueTask ReleaseAsync()
        {
            if (_sink is not null)
            {
                if (_tailActive)
                {
                    // End of step with a held candidate tail. A complete
                    // trailing block is either valid (the final parse executed
                    // it, so this is unreachable) or invalid (drop it to match
                    // the stripped final text). An unterminated tail is
                    // ordinary prose: flush it.
                    if (!ModelToolSelectionParser.TrySplitTrailingBlock(_tail, out _, out _))
                    {
                        await _sink(_tail).ConfigureAwait(false);
                    }

                    _tail = string.Empty;
                    _tailActive = false;
                }
                else if (_held.Count > 0)
                {
                    // Either a held tool-keyed candidate that final parsing did not
                    // consume, or a prefix such as an opening fence/backtick that was
                    // still ambiguous when the provider stream ended. The final parse
                    // already accepted this text as the step result; flush it so no
                    // tail is silently lost at end of stream.
                    foreach (var held in _held)
                    {
                        await _sink(held).ConfigureAwait(false);
                    }
                }
            }

            _held.Clear();
            _decided = true;
            _structured = false;
        }

        private async ValueTask ForwardProseAsync(string delta, string overlap)
        {
            if (!_tailActive)
            {
                var scan = overlap + delta;
                var tagAt = scan.IndexOf(ToolCallOpenTag, StringComparison.OrdinalIgnoreCase);
                if (tagAt < 0)
                {
                    await _sink!(delta).ConfigureAwait(false);
                    return;
                }

                // A tool-call candidate starts mid-stream (possibly split
                // across deltas, reconstructed via overlap): show the prose
                // before it and hold the candidate for end-of-step validation.
                var sinkCount = tagAt - overlap.Length;
                if (sinkCount > 0)
                {
                    await _sink!(delta[..sinkCount]).ConfigureAwait(false);
                }

                _tail = scan[tagAt..];
                _tailActive = true;
                return;
            }

            _tail += delta;
            // A candidate stops being trailing as soon as real prose follows
            // its closing tag: flush everything, it was discussion, not a call.
            var closeAt = _tail.LastIndexOf(ToolCallCloseTag, StringComparison.OrdinalIgnoreCase);
            if (closeAt >= 0
                && !string.IsNullOrWhiteSpace(_tail[(closeAt + ToolCallCloseTag.Length)..]))
            {
                await _sink!(_tail).ConfigureAwait(false);
                _tail = string.Empty;
                _tailActive = false;
            }
        }

        private static string TailOverlap(string value) =>
            value.Length <= TagOverlapChars ? value : value[^TagOverlapChars..];
    }
}
