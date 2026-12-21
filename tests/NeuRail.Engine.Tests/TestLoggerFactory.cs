using NeuRail.TestKit;
using Microsoft.Extensions.Logging;

namespace NeuRail.Engine.Tests;

/// <summary>Gives every category the same <see cref="TestLogger"/>, so a test sees the engine's and the widgets' logs together.</summary>
internal sealed class TestLoggerFactory(TestLogger logger) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) => logger;

    public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();

    public void Dispose()
    {
        // Nothing to release.
    }
}
