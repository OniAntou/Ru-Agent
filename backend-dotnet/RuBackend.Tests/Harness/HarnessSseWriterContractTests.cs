using System.Text;
using Microsoft.AspNetCore.Http;
using RuAgent.Protocol.Harness;
using RuBackend.Harness;
using Xunit;

namespace RuBackend.Tests.Harness;

public sealed class HarnessSseWriterContractTests
{
    [Fact]
    public async Task Durable_frame_is_written_when_the_safe_summary_value_names_a_forbidden_word()
    {
        // "provider" is a bounded safe code (HarnessIdentifier.IsSafeCode). Only a field
        // NAME must be blocked; a typed envelope's value must not make the frame vanish.
        var envelope = new HarnessSafeEventEnvelope(
            ProtocolVersion: 1,
            EventId: "evt_" + new string('a', 32),
            RunId: "run_" + new string('b', 32),
            SessionId: new string('c', 32),
            Sequence: 1,
            EventType: "run.state_changed",
            OccurredAt: "2026-12-27T00:00:00.0000000+00:00",
            Status: "waiting_approval",
            SafeSummary: "provider");
        var context = new DefaultHttpContext();
        using var body = new MemoryStream();
        context.Response.Body = body;

        await HarnessSseWriter.WriteDurableAsync(context.Response, envelope, CancellationToken.None);

        body.Position = 0;
        var text = new StreamReader(body, Encoding.UTF8).ReadToEnd();
        Assert.Contains("id: 1", text, StringComparison.Ordinal);
        Assert.Contains("\"safe_summary\":\"provider\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Envelope_validation_checks_field_names_not_values_while_raw_text_guard_stays()
    {
        Assert.False(HarnessEventContractValidator.ContainsForbiddenFieldName(
            "{\"safe_summary\":\"provider\",\"status\":\"path\"}"));
        Assert.True(HarnessEventContractValidator.ContainsForbiddenFieldName(
            "{\"safe_summary\":\"started\",\"provider\":\"x\"}"));
        Assert.True(HarnessEventContractValidator.ContainsForbiddenFieldName(
            "{\"nested\":{\"output\":\"x\"}}"));
        Assert.True(HarnessEventContractValidator.ContainsForbiddenFieldName("not-json"));

        // The free-form hint guard still rejects a quoted forbidden word anywhere in raw text.
        Assert.True(HarnessEventContractValidator.ContainsForbiddenField("hint text contains \"provider\" as a quoted word"));
    }
}
