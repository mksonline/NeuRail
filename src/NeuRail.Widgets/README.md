# NeuRail.Widgets

**Purpose.** The built-in widgets: one class per widget, one folder per kind (`Inputs`, `Prompts`, `Models`, `Data`, `Flow`, `Media`…; the panel's four groups are on the widgets, DEC-170), and `Shared/` for helpers two or more widgets use. How to write one: `docs/WIDGET_GUIDE.md`; the list: `docs/WIDGET_CATALOG.md`.

**Entry points.** Each `*Widget.cs`; the host registers the assembly with `AddNeuRailWidgets`.

**Invariants.**
- Widgets are declarative: attributes for ports and properties, behaviour in `ExecuteCoreAsync`, no UI or serialization code (golden rule 2).
- No direct I/O: network, files, processes and the environment go through services from the context. The widget analyzer fails the build otherwise (NR1001–NR1005, DEC-052).
- What a model asks to call runs only through `Shared/ModelCalls`, which checks the name and the values first (DEC-139). A widget that loops over calls uses `CallLoop` there, which holds the budgets, the approval and the reports (DEC-140, DEC-141).
- Numbers are NeuRail's, not a model's (DEC-175): the Hub joins (`Data/JoinedTables`, `JoinedRows`) and totals (`Models/HubTables`, `Numbers/Calculation`); a model gets the result.
- Type ids keep the `flowchemy.` prefix (DEC-061); a change to a widget's stored shape bumps its version with a migration.
- Keywords are true ones only (DEC-121).

**Tests to run.** `dotnet test tests/NeuRail.Widgets.Tests` (folders mirror the source; `BuiltInWidgetsTests` checks the catalog and its search metadata).
