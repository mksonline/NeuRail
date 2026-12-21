namespace NeuRail.Web.Client.Api;

/// <summary>A page of a workspace list, as the list endpoints serve it.</summary>
public interface IListPageDto
{
    /// <summary>The page served, counted from 1: the last page when the one asked for is past the end.</summary>
    int Page { get; }
}
