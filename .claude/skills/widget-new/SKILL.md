---
name: widget-new
description: Scaffold a new NeuRail widget with tests and a catalog entry, reusing base-class features. Use when asked to add or create a widget.
argument-hint: "[WidgetName] [Category] [what it does]"
---
# Add a widget

Request: $ARGUMENTS

1. Read `docs/WIDGET_GUIDE.md`. Find the one or two existing widgets closest to this one (same category or same data types) and read them: they set the reference style.
2. Design in five lines before coding: type id, category, inputs (id, type, required, multiple), outputs, properties (editor, default, group), services needed, expected failures. If a data type, converter, credential kind, document parser or UI editor is missing, add it through its registry (`docs/ARCHITECTURE.md` → Extension points), not by special-casing the widget.
3. Rule of two: if a similar widget has logic this one needs, move that logic into `WidgetBase` or a shared helper and refactor the other widget in the same change.
4. Create `src/NeuRail.Widgets/<Category>/<Name>Widget.cs` with XML docs on the class, ports and properties.
5. Create `tests/NeuRail.Widgets.Tests/<Category>/<Name>WidgetTests.cs` using `WidgetTestHarness`, with the descriptor-shape and JSON round-trip tests. The happy path, each expected failure and cancellation follow in the next test pass (DEC-039), unless the owner asks for them now.
6. Add the widget to the catalog table in `docs/WIDGET_GUIDE.md` and note it in the current iteration's progress log.
7. Run the widget tests. The full check waits for the next test pass or the end of the milestone. Report the files added or changed, the widget's line count, and anything moved into shared code.
