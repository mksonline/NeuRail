// Writes the steering example of the Presentation demo into a folder: two workbooks, pictures and storyboard.txt
// (the same files the tests use, from NeuRail.TestKit). Point a document store that reads and adds at the folder,
// make a Decks folder inside it, and follow the demo in the M13.1 plan.
// Usage: dotnet run scripts/make-media-demo.cs <folder>
#:project ../tests/NeuRail.TestKit/NeuRail.TestKit.csproj
using NeuRail.TestKit.Media;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: dotnet run scripts/make-media-demo.cs <folder>");
    return 2;
}

var folder = Path.GetFullPath(args[0]);
Directory.CreateDirectory(Path.Join(folder, "Decks"));
foreach (var (name, bytes) in SteeringFixture.Files())
{
    var path = Path.Join(folder, name);
    if (File.Exists(path))
    {
        Console.WriteLine($"Kept {name} (already there).");
        continue;
    }

    await File.WriteAllBytesAsync(path, bytes);
    Console.WriteLine($"Wrote {name}.");
}

Console.WriteLine($"Done: {folder}. The store must offer .txt, .xlsx, .pptx, .pdf, .png and .jpg files.");
return 0;
