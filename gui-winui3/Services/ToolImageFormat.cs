using System;

namespace RuApp.Services;

/// <summary>
/// Names the encoding of a stored tool image from its leading bytes, so Save as offers the
/// right file type. The stored payload is the image exactly as the tool returned it, and the
/// payload carries no file name or media type the GUI could trust.
/// </summary>
internal static class ToolImageFormat
{
    /// <summary>The extension (with its dot) of a recognised image, else ".png".</summary>
    internal static string DetectExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return ".jpg";
        }

        if (bytes.Length >= 6 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == '8')
        {
            return ".gif";
        }

        if (bytes.Length >= 12
            && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
        {
            return ".webp";
        }

        if (bytes.Length >= 2 && bytes[0] == 'B' && bytes[1] == 'M')
        {
            return ".bmp";
        }

        // The tool pipeline normalizes screenshots to PNG; an unrecognised payload is saved as
        // PNG rather than refused, and the decoder has already accepted it as an image.
        return ".png";
    }

    /// <summary>A file name for Save as: the caption reduced to safe characters plus the extension.</summary>
    internal static string SuggestFileName(string caption, ReadOnlySpan<byte> bytes)
    {
        var chars = new char[Math.Min(caption.Length, 48)];
        var length = 0;
        var previousDash = true;
        foreach (var c in caption)
        {
            if (length >= chars.Length)
            {
                break;
            }

            if (char.IsAsciiLetterOrDigit(c))
            {
                chars[length++] = char.ToLowerInvariant(c);
                previousDash = false;
            }
            else if (!previousDash)
            {
                chars[length++] = '-';
                previousDash = true;
            }
        }

        var stem = new string(chars, 0, length).Trim('-');
        if (stem.Length == 0)
        {
            stem = "image";
        }

        return stem + DetectExtension(bytes);
    }
}
