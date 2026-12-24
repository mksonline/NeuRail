using NeuRail.Core.Data;
using NeuRail.Infrastructure.Data;
using NeuRail.Infrastructure.Descriptions;
using NeuRail.Infrastructure.Tables;
using Microsoft.Extensions.DependencyInjection;

namespace NeuRail.Infrastructure.Tests.Descriptions;

/// <summary>Says something about a table or file as a save does: on the structure and in the place the source has now.</summary>
internal static class SourceSaying
{
    public static (string Column, ColumnEdit Edit) Lower(string column) => (column, new ColumnEdit { Label = Sensitivity.Internal, From = Sensitivity.Confidential, Reason = "only test data" });

    public static (string Column, ColumnEdit Edit) Raise(string column) => (column, new ColumnEdit { Label = Sensitivity.Confidential });

    public static (string Column, ColumnEdit Edit) TurnOff(string column) => (column, new ColumnEdit { Status = SourceEdits.Hidden });

    public static Task SayAsync(this TestHost host, string source, string name, params (string Column, ColumnEdit Edit)[] edits) =>
        host.SayAsync(source, name, new SourceEdits { Columns = edits.ToDictionary(each => each.Column, each => each.Edit, StringComparer.Ordinal) });

    public static async Task SayAsync(this TestHost host, string source, string name, SourceEdits said)
    {
        var token = TestContext.Current.CancellationToken;
        await using var scope = host.CreateScope();
        var tables = scope.ServiceProvider.GetRequiredService<DataTableSource>();
        var structure = source.StartsWith('$') ? (await tables.LookAsync(source, name, token)).Structure
            : (await tables.StructuresAsync(source, token)).Structures.Single(each => each.Name == name);
        var db = scope.ServiceProvider.GetRequiredService<NeuRailDbContext>();
        var known = await SourceEditStore.FindAsync(db, structure.Key.Source, [structure.Key.Table], token);
        Assert.True(await SourceEditStore.PutAsync(db, structure, said.Reviewed(structure, await tables.PlaceOfAsync(source, token)), known.FirstOrDefault(each => each.Object == structure.Object)?.Version ?? 0, "ada", DateTime.UtcNow, token));
        await db.SaveChangesAsync(token);
    }
}
