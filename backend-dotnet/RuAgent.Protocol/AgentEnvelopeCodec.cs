namespace RuAgent.Protocol;

/// <summary>
/// Wire-level bounds shared by the live in-process contracts. The v1/v2 JSON codec that used to
/// serialize, parse and validate <see cref="AgentEnvelope"/> went away with the out-of-process
/// transport; only the protocol version production checks and the identity length bound remain.
/// </summary>
public static class AgentEnvelopeCodec
{
    public const int ProtocolVersionV2 = 2;
    public const int MaxIdLength = 128;
}
