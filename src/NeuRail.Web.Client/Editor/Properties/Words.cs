using System.Text;

namespace NeuRail.Web.Client.Editor.Properties;

/// <summary>Turns ids such as <c>veryFormal</c> into words for people, such as "Very formal".</summary>
public static class Words
{
    /// <summary>Splits a camel-case id into words, capitalizing only the first.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The words.</returns>
    public static string Humanize(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        var text = new StringBuilder(id.Length + 4);
        for (var i = 0; i < id.Length; i++)
        {
            var c = id[i];
            if (i == 0)
            {
                text.Append(char.ToUpperInvariant(c));
            }
            else if (char.IsUpper(c))
            {
                text.Append(' ').Append(char.ToLowerInvariant(c));
            }
            else
            {
                text.Append(c);
            }
        }

        return text.ToString();
    }
}
