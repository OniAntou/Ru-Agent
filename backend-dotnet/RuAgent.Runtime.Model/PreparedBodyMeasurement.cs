using System.Security.Cryptography;
using System.Text;
using RuAgent.Protocol.Harness;
using RuAgent.Runtime.Adapters.Models;

namespace RuAgent.Runtime.Model;

/// <summary>
/// One encoding, one parse and one hash per prepared provider body. The bytes are
/// shared by context accounting and the wire hash instead of each pass re-encoding
/// the same serialized request.
/// </summary>
internal sealed record PreparedBodyMeasurement(
    int Bytes,
    long ImageBase64Bytes,
    int ImageCount,
    ContextTokenBreakdown? ContextTokens,
    string Sha256);

internal static class PreparedBodyMeasurementFactory
{
    public static PreparedBodyMeasurement? Measure(ModelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.PreparedBodyJson is not { } body) return null;
        return Measure(Encoding.UTF8.GetBytes(body), request.AllImages);
    }

    public static PreparedBodyMeasurement Measure(ReadOnlyMemory<byte> utf8Body, IEnumerable<ModelImage> images)
    {
        ArgumentNullException.ThrowIfNull(images);
        long imageBase64Bytes = 0;
        var imageCount = 0;
        foreach (var image in images)
        {
            imageBase64Bytes += Encoding.UTF8.GetByteCount(image.Base64Data);
            imageCount++;
        }

        var hash = Convert.ToHexString(SHA256.HashData(utf8Body.Span)).ToLowerInvariant();
        var breakdown = RequestContextEstimator.Measure(utf8Body, imageBase64Bytes, imageCount);
        return new(utf8Body.Length, imageBase64Bytes, imageCount, breakdown, hash);
    }
}
