# NeuRail.Analyzers

**Purpose.** The widget analyzer (`WidgetIsolationAnalyzer`, DEC-052): build errors NR1001–NR1005 when a widget assembly calls the network, files, processes or the process environment directly, or emits, loads or calls native code at run time. It runs inside the compiler of every widget assembly, not in the app.

**Entry points.** `WidgetIsolationAnalyzer.cs`; rule ids in `AnalyzerReleases.*.md`.

**Invariants.**
- `netstandard2.0`, references Microsoft.CodeAnalysis only, never a NeuRail project.
- Build time only (`PrivateAssets="all"`); never shipped with the app.
- A new rule gets a new id and a row in `AnalyzerReleases.Unshipped.md`.

**Tests to run.** `dotnet test tests/NeuRail.Analyzers.Tests`.
