namespace RuAgent.Runtime.Adapters.Models;

public sealed record ModelToolFragment
{
    public ModelToolFragment(string? providerCallId, string toolName, string argumentsFragment)
    {
        if (providerCallId is not null && (providerCallId.Length == 0 || providerCallId.Length > 256))
        {
            throw new ArgumentException("Provider call identifier exceeds the adapter cap.", nameof(providerCallId));
        }

        if (toolName is null || toolName.Length > 128 || toolName.Contains('\0'))
        {
            throw new ArgumentException("Tool name exceeds the adapter cap.", nameof(toolName));
        }

        // The assembled call's argument count is bounded once by
        // AgentToolArgumentLimits.MaximumArgumentBytes; a 64 KiB fragment cap here would
        // reject legal large write_file/edit_file calls after the streaming assembler
        // already accepted them, before the model step can even see the call.
        if (argumentsFragment is null
            || System.Text.Encoding.UTF8.GetByteCount(argumentsFragment) > RuAgent.Protocol.AgentToolArgumentLimits.MaximumArgumentBytes
            || argumentsFragment.Contains('\0'))
        {
            throw new ArgumentException("Tool argument fragment exceeds the adapter cap.", nameof(argumentsFragment));
        }

        ProviderCallId = providerCallId;
        ToolName = toolName;
        ArgumentsFragment = argumentsFragment;
    }

    public string? ProviderCallId { get; }

    public string ToolName { get; }

    public string ArgumentsFragment { get; }
}
