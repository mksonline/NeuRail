namespace NeuRail.Infrastructure.Data;

/// <summary>A row that belongs to one workspace. <see cref="NeuRailDbContext"/> filters and checks these rows.</summary>
public interface IWorkspaceOwned
{
    /// <summary>The workspace that owns the row. Left empty on a new row, it is set to the current workspace on save.</summary>
    Guid WorkspaceId { get; set; }
}
