using NeuRail.Core.Descriptors;
using NeuRail.Infrastructure.Readiness;
using NeuRail.Web.Runs;

namespace NeuRail.Web.Tests.Runs;

/// <summary>
/// A widget's <c>[Requires]</c> entry checked against what the server found (R1.54): missing and too-old components
/// give a plain-language problem with what to do, an alternative when the widget names one; enough gives none.
/// </summary>
public sealed class RequirementCheckerTests
{
    private static readonly EnvironmentComponent Ocr = EnvironmentDetector.Components.Single(component => component.Id == EnvironmentDetector.Ocr);

    [Fact]
    public async Task CheckAsync_FoundAndNewEnough_ReturnsNull()
    {
        var checker = Checker(new ComponentStatus(Ocr, Found: true, "5.3.4", "tesseract", "/usr/bin/tesseract"));

        Assert.Null(await checker.CheckAsync(new RequirementDescriptor(EnvironmentDetector.Ocr, "5.0", null, null, false), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckAsync_FoundWithoutAMinimum_ReturnsNull()
    {
        var checker = Checker(new ComponentStatus(Ocr, Found: true, null, "tesseract", "/usr/bin/tesseract"));

        Assert.Null(await checker.CheckAsync(new RequirementDescriptor(EnvironmentDetector.Ocr, null, null, null, false), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckAsync_TooOld_SaysToUpdateAndOffersTheAlternative()
    {
        var checker = Checker(new ComponentStatus(Ocr, Found: true, "4.1.1", "tesseract", "/usr/bin/tesseract"));

        var problem = await checker.CheckAsync(new RequirementDescriptor(EnvironmentDetector.Ocr, "5.0", null, "upload a text PDF.", false), TestContext.Current.CancellationToken);

        Assert.NotNull(problem);
        Assert.Equal($"{Ocr.Name} 4.1.1 is older than the 5.0 this widget needs.", problem.Message);
        Assert.Equal($"Update {Ocr.Name}. Or: upload a text PDF.", problem.Recommendation);
    }

    [Fact]
    public async Task CheckAsync_Missing_SaysWhatItIsForAndHowToInstall()
    {
        var checker = Checker(new ComponentStatus(Ocr, Found: false, null, null, null));

        var problem = await checker.CheckAsync(new RequirementDescriptor(EnvironmentDetector.Ocr, null, "reads scanned pages", "upload a text PDF.", false), TestContext.Current.CancellationToken);

        Assert.NotNull(problem);
        Assert.Equal($"{Ocr.Name} isn't installed on this server; it reads scanned pages.", problem.Message);
        Assert.Equal($"{Ocr.Install} Or: upload a text PDF.", problem.Recommendation);
    }

    [Fact]
    public async Task CheckAsync_ComponentTheServerDoesntKnow_NamesItAndSaysToInstallIt()
    {
        var checker = Checker();

        var problem = await checker.CheckAsync(new RequirementDescriptor("ffmpeg", null, null, "", false), TestContext.Current.CancellationToken);

        Assert.NotNull(problem);
        Assert.Equal("ffmpeg isn't installed on this server.", problem.Message);
        Assert.Equal("Install ffmpeg on the server.", problem.Recommendation);
    }

    [Fact]
    public async Task CheckAsync_NoRequirement_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => Checker().CheckAsync(null!, TestContext.Current.CancellationToken));

    private static RequirementChecker Checker(params ComponentStatus[] statuses)
    {
        var detector = new EnvironmentDetector(TimeProvider.System);
        detector.Pin(statuses);
        return new RequirementChecker(detector);
    }
}
