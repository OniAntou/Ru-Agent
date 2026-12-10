using System.Text;

namespace RuBackend.Conversation;

public interface IStreamSanitizer
{
    string Append(string raw, string delta);

    string Visible(string raw);
}

public sealed class StreamSanitizer : IStreamSanitizer
{
    public string Append(string raw, string delta)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(delta);
        if (delta.StartsWith(raw, StringComparison.Ordinal))
        {
            return delta;
        }

        if (raw.StartsWith(delta, StringComparison.Ordinal))
        {
            return raw;
        }

        var maximum = Math.Min(raw.Length, delta.Length);
        for (var length = maximum; length > 0; length--)
        {
            if (raw.AsSpan(raw.Length - length).SequenceEqual(delta.AsSpan(0, length)))
            {
                return raw + delta[length..];
            }
        }

        return raw + delta;
    }

    public string Visible(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return raw
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Normalize(NormalizationForm.FormC);
    }
}
