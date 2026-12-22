using System.Reflection;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;

namespace NeuRail.Web.Tests;

/// <summary>
/// Disposes the rate limiters ASP.NET Core's middleware makes for itself and never gives back. Each has a timer that ticks
/// ten times a second and holds its whole host: nothing for a server, which has one, but the suite starts about a thousand
/// hosts, and they grew to 13 GB. There is no public way to the middleware, so this follows the request pipeline's fields;
/// if ASP.NET Core changes them it finds nothing, and the hosts only stay in memory again.
/// </summary>
internal static class RateLimiterRelease
{
    // The pipeline is some thirty delegates long; the limit only guards against a walk that goes astray.
    private const int MaxObjects = 5_000;

    /// <summary>Disposes the limiters of a stopped server.</summary>
    /// <param name="server">The server.</param>
    /// <returns>How many were disposed.</returns>
    public static int Release(TestServer server)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance) { server };
        var queue = new Queue<object>([server]);
        var released = 0;
        while (queue.TryDequeue(out var item) && seen.Count < MaxObjects)
        {
            foreach (var value in Fields(item))
            {
                if (value is PartitionedRateLimiter<HttpContext> limiter && item.GetType().Assembly == typeof(RateLimiterOptions).Assembly)
                {
                    limiter.Dispose();
                    released++;
                }
                else if (Next(value) is { } next && seen.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        return released;
    }

    // From one step of the pipeline to the next: a delegate's target, or the server's own wrappers around the first one.
    private static object? Next(object? value) => value switch
    {
        RequestDelegate step => step.Target,
        not null and not Delegate when value.GetType().Namespace is "Microsoft.AspNetCore.TestHost" or "Microsoft.AspNetCore.Hosting" => value,
        _ => null,
    };

    private static IEnumerable<object?> Fields(object item)
    {
        for (var type = item.GetType(); type is not null; type = type.BaseType)
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(field => !field.FieldType.IsPointer && !field.FieldType.IsByRefLike))
            {
                yield return field.GetValue(item);
            }
        }
    }
}
