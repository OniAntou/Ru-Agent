using RuAgent.Harness.Core;
using RuBackend.Conversation;

namespace RuBackend.Harness;

public sealed class AgentReplyPolicy : IAgentReplyPolicy
{
    private readonly IMetadataPolicy _metadata;

    public AgentReplyPolicy(IMetadataPolicy metadata)
    {
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    public ValueTask<AgentReplyPresentation> PrepareAsync(
        AgentRun run,
        string rawText,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(rawText);
        cancellationToken.ThrowIfCancellationRequested();

        var visible = _metadata.StripVoiceMarkers(rawText);
        return ValueTask.FromResult(new AgentReplyPresentation(visible));
    }
}
