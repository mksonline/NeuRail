using NeuRail.Core.Data;
using NeuRail.Engine;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Tables;
using NeuRail.Web.Client.Api;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace NeuRail.Web.Api;

/// <summary>
/// Pinned sample data (R3.24, DEC-091): <c>GET …/projects/{id}/workflows/{workflowId}/pins</c>, and <c>PUT</c> and
/// <c>DELETE …/pins/{widgetId}/{portId}</c>. Authenticated, antiforgery-checked and scoped to the caller's workspace (another
/// workspace's project is 404). Values are stored masked and never exported; only editor runs with Use pins take them.
/// </summary>
internal static class PinEndpoints
{
    private const int PreviewLength = 200;

    /// <summary>Maps the endpoints.</summary>
    /// <param name="api">The API group.</param>
    public static void MapPinEndpoints(this RouteGroupBuilder api)
    {
        var pins = api.MapGroup("/projects/{id:guid}/workflows/{workflowId}/pins");
        pins.MapGet("", ListAsync);
        pins.MapPut("/{widgetId}/{portId}", PutAsync);
        pins.MapDelete("/{widgetId}/{portId}", DeleteAsync);
    }

    /// <summary>The pins of a workflow as a run takes them: text as stored, tables read back (DEC-091).</summary>
    /// <param name="db">The workspace-scoped database.</param>
    /// <param name="projectId">The project.</param>
    /// <param name="workflowId">The workflow.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The pins.</returns>
    public static async Task<List<PortPin>> ForRunAsync(NeuRailDbContext db, Guid projectId, string workflowId, CancellationToken cancellationToken)
    {
        var rows = await db.Pins.AsNoTracking().Where(row => row.ProjectId == projectId && row.WorkflowId == workflowId).ToListAsync(cancellationToken);
        return [.. rows.Select(row => new PortPin(row.WidgetId, row.PortId, row.DataType == BuiltInDataTypes.Table.Id ? PinValues.ReadTable(row.Value) : row.Value))];
    }

    private static async Task<Results<NotFound, Ok<List<PinDto>>>> ListAsync(Guid id, string workflowId, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Projects.AnyAsync(project => project.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        var rows = await db.Pins.AsNoTracking()
            .Where(row => row.ProjectId == id && row.WorkflowId == workflowId)
            .OrderBy(row => row.WidgetId).ThenBy(row => row.PortId)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(rows.Select(Dto).ToList());
    }

    private static async Task<Results<NotFound, ValidationProblem, Ok<PinDto>>> PutAsync(
        Guid id, string workflowId, string widgetId, string portId, PinInputDto input, NeuRailDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!IsId(workflowId) || !IsId(widgetId) || !IsPortId(portId)
            || !await db.Projects.AnyAsync(project => project.Id == id, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        if (Problem(input) is { } problem)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { [problem.Field] = [problem.Message] });
        }

        string value;
        if (input.DataType == BuiltInDataTypes.Table.Id)
        {
            if (PinValues.FromCsv(input.Value, $"{widgetId}.{portId}") is not { } table)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["value"] = ["Paste CSV whose first line names the columns."] });
            }

            value = PinValues.StoreTable(table);
        }
        else
        {
            value = PinValues.MaskText(input.Value);
        }

        var row = await db.Pins.FirstOrDefaultAsync(row => row.ProjectId == id && row.WorkflowId == workflowId && row.WidgetId == widgetId && row.PortId == portId, cancellationToken);
        if (row is null)
        {
            if (await db.Pins.CountAsync(pin => pin.ProjectId == id && pin.WorkflowId == workflowId, cancellationToken) >= PinRecord.MaxPerWorkflow)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["value"] = [$"A workflow keeps at most {PinRecord.MaxPerWorkflow} pins. Remove one first."],
                });
            }

            row = new PinRecord { ProjectId = id, WorkflowId = workflowId, WidgetId = widgetId, PortId = portId, DataType = input.DataType, Value = value };
            db.Pins.Add(row);
        }

        row.DataType = input.DataType;
        row.Value = value;
        row.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(Dto(row));
    }

    private static async Task<Results<NotFound, NoContent>> DeleteAsync(
        Guid id, string workflowId, string widgetId, string portId, NeuRailDbContext db, CancellationToken cancellationToken)
    {
        var deleted = await db.Pins
            .Where(row => row.ProjectId == id && row.WorkflowId == workflowId && row.WidgetId == widgetId && row.PortId == portId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? TypedResults.NotFound() : TypedResults.NoContent();
    }

    // The workflow format's id rules (docs/WORKFLOW_FORMAT.md): ids are a-z, 0-9 and "-", ports start with a letter.
    private static bool IsId(string value) =>
        value.Length is > 0 and <= PinRecord.MaxIdLength && value.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    private static bool IsPortId(string value) =>
        value.Length is > 0 and <= PinRecord.MaxIdLength && char.IsAsciiLetterLower(value[0]) && value.All(char.IsAsciiLetterOrDigit);

    private static (string Field, string Message)? Problem(PinInputDto? input) => input switch
    {
        null => ("value", "Send the sample data."),
        { DataType: var type } when type != BuiltInDataTypes.Text.Id && type != BuiltInDataTypes.Table.Id => ("dataType", "Pins hold text or a table."),
        { Value: null } => ("value", "Send the sample data."),
        { Value.Length: > PinRecord.MaxValueLength } => ("value", $"Sample data can be at most {PinRecord.MaxValueLength / 1024} KB."),
        _ => null,
    };

    private static PinDto Dto(PinRecord row)
    {
        var text = row.DataType == BuiltInDataTypes.Table.Id ? TablePreview(row.Value) : row.Value;
        return new PinDto(row.WidgetId, row.PortId, row.DataType, text.Length > PreviewLength ? text[..PreviewLength] + "…" : text);
    }

    private static string TablePreview(string json)
    {
        var table = PinValues.ReadTable(json);
        return $"{table.Rows.Count} rows: {string.Join(", ", table.Columns.Select(column => column.Name))}";
    }
}
