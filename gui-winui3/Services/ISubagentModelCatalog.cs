using RuApp.Models;

namespace RuApp.Services;

/// <summary>
/// The chat's provider catalogs, lent to the subagent composer's model and reasoning
/// pickers. Picking here saves nothing to the chat's own model: the composer sends the
/// choice to the Host for the child's next attempt.
/// </summary>
public interface ISubagentModelCatalog
{
    /// <summary>A fresh picker tree, raised while a picker opened here is open.</summary>
    event Action<ProviderModelPickerProjection>? ProjectionReady;

    /// <summary>Opens a picker that marks <paramref name="backend"/>/<paramref name="model"/> as chosen.</summary>
    void OpenPicker(string? backend, string? model);

    void ClosePicker();

    void SetSearchText(string searchText);

    /// <summary>The efforts the model offers; just "default" until its catalog arrives.</summary>
    IReadOnlyList<ProviderReasoningOption> ReasoningOptions(string backend, string model);

    string ProviderDisplayName(string backend);
}
