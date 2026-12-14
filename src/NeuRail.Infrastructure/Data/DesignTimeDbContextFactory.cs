using System.Diagnostics.CodeAnalysis;
using NeuRail.Infrastructure.Workspaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace NeuRail.Infrastructure.Data;

/// <summary>Lets <c>dotnet tool run dotnet-ef migrations add …</c> build the model without the web host.</summary>
[ExcludeFromCodeCoverage(Justification = "Design-time entry point for dotnet-ef; it never runs in the app.")]
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<NeuRailDbContext>
{
    /// <inheritdoc />
    public NeuRailDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<NeuRailDbContext>().UseSqlite("Data Source=design-time.db").Options, FixedWorkspaceContext.None);
}
