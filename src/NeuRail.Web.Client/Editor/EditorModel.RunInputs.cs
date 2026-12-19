using System.Text.Json;
using System.Text.Json.Nodes;
using NeuRail.Core.Services;

namespace NeuRail.Web.Client.Editor;

// Run inputs (R2.18): a starter widget such as Start declares them, one per entry of its variables property, as
// "type[, required][= default]"; the run panel asks for them before each run.
public sealed partial class EditorModel
{
    /// <summary>
    /// Lists the run inputs the workflow's starter widgets declare (widgets with no inputs that set run variables),
    /// in canvas order. Entries that don't parse are left out: the card's badge and Check report them.
    /// </summary>
    /// <returns>The inputs, each name once.</returns>
    public IReadOnlyList<RunInput> RunInputs()
    {
        var inputs = new List<RunInput>();
        foreach (var node in _nodes)
        {
            if (node.Descriptor is not { IsStarter: true, VariablesProperty: { } property } || node.Properties[property] is not JsonObject entries)
            {
                continue;
            }

            foreach (var (name, spec) in entries)
            {
                var text = spec is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
                if (RunInput.TryParse(name.Trim(), text, out var input, out _)
                    && input is not null
                    && !inputs.Exists(known => string.Equals(known.Name, input.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    inputs.Add(input);
                }
            }
        }

        return inputs;
    }
}
