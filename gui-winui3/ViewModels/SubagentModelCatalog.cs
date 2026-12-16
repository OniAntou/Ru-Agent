using RuApp.Models;
using RuApp.Services;

namespace RuApp.ViewModels;

/// <summary>
/// Lends the chat's provider catalogs to a subagent composer's pickers. The picker tree
/// marks the subagent's model, and picking here saves nothing to the chat's own selection.
/// </summary>
internal sealed class SubagentModelCatalog(ChatModelPickerViewModel models) : ISubagentModelCatalog
{
    public event Action<ProviderModelPickerProjection>? ProjectionReady;

    /// <summary>True while a subagent's picker is open, so the trees go to it.</summary>
    internal bool IsPickerOpen { get; private set; }

    public void OpenPicker(string? backend, string? model)
    {
        IsPickerOpen = true;
        models.BeginExternalPick(backend, model);
        models.OnPickerOpened();
    }

    public void ClosePicker()
    {
        if (!IsPickerOpen) return;
        IsPickerOpen = false;
        models.OnPickerClosed();
    }

    /// <summary>
    /// The chat's own picker is opening. A subagent picker whose flyout never reported
    /// closing (its view went away mid-pick) stops receiving trees, so the chat gets them.
    /// </summary>
    internal void YieldToChat()
    {
        IsPickerOpen = false;
        models.EndExternalPick();
    }

    public void SetSearchText(string searchText) => models.SetSearchText(searchText);

    public IReadOnlyList<ProviderReasoningOption> ReasoningOptions(string backend, string model) =>
        models.ReasoningOptionsFor(backend, model);

    public string ProviderDisplayName(string backend) => models.ProviderDisplayName(backend);

    internal void Publish(ProviderModelPickerProjection projection) => ProjectionReady?.Invoke(projection);
}
