using System.Text.RegularExpressions;

namespace RuBackend.Conversation;

public interface IMetadataPolicy
{
    /// <summary>The reply text a user sees: horizontal whitespace collapsed, blank runs bounded.</summary>
    string VisibleText(string text);
}

public sealed partial class MetadataPolicy : IMetadataPolicy
{
    public const string EmptyResponseText = "(Lỗi xử lý: không phản hồi được yêu cầu này.)";

    public string VisibleText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var visible = CollapseWhitespace(text);
        return string.IsNullOrWhiteSpace(visible) ? EmptyResponseText : visible;
    }

    private static string CollapseWhitespace(string value)
    {
        // Giữ xuống dòng cho replay: chỉ gộp khoảng trắng ngang,
        // 3+ dòng trống gộp còn tối đa 2. Gộp \s+ cũ nuốt \n\n
        // thành 1 space nên session mở lại dính thành 1 cục.
        var normalized = value.Replace("\r\n", "\n").Replace('\r', '\n');
        normalized = HorizontalWhitespace().Replace(normalized, " ");
        normalized = ExcessNewlines().Replace(normalized, "\n\n");
        var lines = normalized.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = lines[i].TrimEnd();
        }

        return string.Join("\n", lines).Trim();
    }

    [GeneratedRegex(@"[ \t\f\v\xA0]+", RegexOptions.CultureInvariant)]
    private static partial Regex HorizontalWhitespace();

    [GeneratedRegex(@"\n{3,}", RegexOptions.CultureInvariant)]
    private static partial Regex ExcessNewlines();
}
