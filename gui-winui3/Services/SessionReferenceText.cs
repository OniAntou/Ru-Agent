namespace RuApp.Services;

/// <summary>The mention another chat's message uses to bring this session in as background (ADR 0071).</summary>
public static class SessionReferenceText
{
    public static string For(string sessionId) => "@session:" + sessionId.Trim();
}
