// Writes the Claude demo into a folder (Iteration 7's demo steps 1 to 3 on Claude): claude-demo.flowchemy.json (one project
// with three workflows: Claude in a Hub, an agent with two tools in a Hub, a Lead Agent with two helpers), tools/find_order.ps1
// and tools/add_note.ps1 (the two tools, for the Tools page), notes.txt (where add_note writes) and README.md (the tools'
// fields). No file holds a key: every workflow names the assistant "Claude demo", and the key goes into its credential
// "Claude_demo" in the app. Follow docs/help/claude-demo.md.
// Usage: dotnet run scripts/make-claude-demo.cs <folder>
#:project ../tests/NeuRail.TestKit/NeuRail.TestKit.csproj
using NeuRail.TestKit;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: dotnet run scripts/make-claude-demo.cs <folder>");
    return 2;
}

var folder = Path.GetFullPath(args[0]);
// It writes README.md and more, so it takes only a new folder or one it made before.
if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() && !File.Exists(Path.Join(folder, ClaudeDemo.ProjectFile)))
{
    Console.Error.WriteLine($"{folder} holds other files. Give a new or empty folder.");
    return 2;
}

foreach (var (name, text) in ClaudeDemo.Files(folder))
{
    var path = Path.Join(folder, name);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    // A second run keeps the notes the demo wrote.
    if (name == ClaudeDemo.NotesFile && File.Exists(path))
    {
        Console.WriteLine($"Kept {name}");
        continue;
    }

    File.WriteAllText(path, text);
    Console.WriteLine($"Wrote {name}");
}

Console.WriteLine($"Done: {folder}. Next: docs/help/claude-demo.md.");
return 0;
