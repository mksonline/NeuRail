namespace NeuRail.Core.Widgets;

/// <summary>A reference to a file uploaded to the project, written in workflow files as <c>{ "id": …, "name": … }</c>.</summary>
/// <param name="Id">The stored file's id.</param>
/// <param name="Name">The file name the user uploaded, for example <c>sample.md</c>.</param>
public readonly record struct FileRef(string Id, string Name)
{
    /// <summary>Whether no file is selected.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Id);
}
