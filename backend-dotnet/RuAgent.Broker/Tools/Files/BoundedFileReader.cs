using RuAgent.Broker.Tools.Paths;

namespace RuAgent.Broker.Tools.Files;

/// <summary>
/// Reads a whole file through <see cref="HardLinkGuard"/> without ever buffering more than
/// <c>maxBytes</c>: a file that grows past the limit while being read still fails with
/// the caller's bounded code instead of exhausting memory.
/// </summary>
internal static class BoundedFileReader
{
    private const int ChunkBytes = 81920;

    public static byte[] ReadAllBytes(string canonicalPath, int maxBytes, string tooLargeCode)
    {
        using var stream = HardLinkGuard.OpenRead(
            canonicalPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            ChunkBytes,
            FileOptions.SequentialScan);
        using var output = new MemoryStream(Math.Min(maxBytes, ChunkBytes));
        var buffer = new byte[Math.Min(maxBytes, ChunkBytes)];
        while (true)
        {
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            if (output.Length > maxBytes - read)
            {
                throw new ArgumentException(tooLargeCode);
            }

            output.Write(buffer, 0, read);
        }

        return output.ToArray();
    }
}
