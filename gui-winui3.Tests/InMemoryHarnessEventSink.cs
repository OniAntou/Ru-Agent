namespace RuApp.Services;

/// <summary>
/// Test double for <see cref="HarnessEventSink"/>: no event file, so the tests
/// exercise the allowlist and field-privacy contract without touching disk. It
/// lives with the tests because the GUI product never constructs one.
/// </summary>
internal sealed class InMemoryHarnessEventSink : HarnessEventSink
{
}
