using System.Text.Json.Serialization;

namespace Flowchemy.Web.Client.Api;

/// <summary>Where a document store's files are (R1.40, Q20); JSON says <c>local</c>, <c>network</c>, <c>onedrive</c>, <c>uploaded</c> or <c>googledrive</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentStoreKind>))]
public enum DocumentStoreKind
{
    /// <summary>A folder on the server, inside a local root.</summary>
    [JsonStringEnumMemberName("local")]
    Local,

    /// <summary>A folder on a network share the server has mounted.</summary>
    [JsonStringEnumMemberName("network")]
    Network,

    /// <summary>A folder in a OneDrive.</summary>
    [JsonStringEnumMemberName("onedrive")]
    OneDrive,

    /// <summary>Files uploaded to the store on the Document Stores page.</summary>
    [JsonStringEnumMemberName("uploaded")]
    Uploaded,

    /// <summary>A folder in a Google Drive.</summary>
    [JsonStringEnumMemberName("googledrive")]
    GoogleDrive,
}

/// <summary>How sensitive a document store's content is (R1.55, DEC-048); JSON says <c>public</c>, <c>internal</c> or <c>confidential</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StoreSensitivity>))]
public enum StoreSensitivity
{
    /// <summary>Content anyone may see.</summary>
    [JsonStringEnumMemberName("public")]
    Public,

    /// <summary>Content for the workspace; the default.</summary>
    [JsonStringEnumMemberName("internal")]
    Internal,

    /// <summary>Content that goes only to local models and hosts.</summary>
    [JsonStringEnumMemberName("confidential")]
    Confidential,
}
