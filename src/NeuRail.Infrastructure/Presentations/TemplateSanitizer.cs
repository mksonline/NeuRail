using DocumentFormat.OpenXml.Packaging;
using NeuRail.Core.Widgets;

namespace NeuRail.Infrastructure.Presentations;

/// <summary>
/// Makes a user's template safe to build on (plan §6, docs/SECURITY.md): a template with macros or embedded controls is
/// refused; external relationships (linked pictures, hyperlinks to files, linked OLE objects) are dropped from every part,
/// so a deck never fetches anything when it opens.
/// </summary>
internal static class TemplateSanitizer
{
    /// <summary>Cleans the template in place.</summary>
    /// <exception cref="WidgetException">It has macros or ActiveX controls.</exception>
    public static void Clean(PresentationDocument document)
    {
        var parts = Parts(document).ToList();
        if (parts.Any(part => part is VbaProjectPart or EmbeddedControlPersistencePart || (part is CustomXmlPart && part.ContentType.Contains("activeX", StringComparison.OrdinalIgnoreCase))))
        {
            throw new WidgetException("The template has macros or controls; NeuRail doesn't use them.", "Save the template as a .potx without macros.");
        }

        foreach (var part in parts)
        {
            foreach (var external in part.ExternalRelationships.ToList())
            {
                part.DeleteExternalRelationship(external);
            }

            foreach (var link in part.HyperlinkRelationships.Where(link => link.IsExternal && !(link.Uri.IsAbsoluteUri && link.Uri.Scheme is "http" or "https" or "mailto")).ToList())
            {
                part.DeleteReferenceRelationship(link);
            }
        }
    }

    private static IEnumerable<OpenXmlPart> Parts(PresentationDocument document)
    {
        var seen = new HashSet<OpenXmlPart>();
        var queue = new Queue<OpenXmlPart>(document.Parts.Select(pair => pair.OpenXmlPart));
        while (queue.Count > 0)
        {
            var part = queue.Dequeue();
            if (!seen.Add(part))
            {
                continue;
            }

            yield return part;
            foreach (var child in part.Parts)
            {
                queue.Enqueue(child.OpenXmlPart);
            }
        }
    }
}
