---
paths:
  - "src/NeuRail.Widgets*/**/*.cs"
  - "tests/NeuRail.Widgets*/**/*.cs"
---
# Widget rules
Full guide: `docs/WIDGET_GUIDE.md`. Scaffold new widgets with `/widget-new`.

- One widget per file, `sealed`, named `<Name>Widget`, deriving from `WidgetBase` with a `[Widget]` attribute. Built-in type ids are `flowchemy.<kebab-name>` (prefix kept on purpose, DEC-061); never change a published type id.
- Ports: `[Input]`/`[Output]` on `Input<T>`/`Output<T>` properties. Port ids come from property names, so renaming one is a breaking change: bump `Version` and add a migration.
- Properties: `[Property]` on public get/set properties with safe defaults. Secrets are never properties; reference a credential (`CredentialRef`).
- Behaviour goes in `ExecuteCoreAsync` only. Get services from `context.Services`; don't create HTTP clients or touch the file system directly.
- Expected failures: throw `WidgetException` with a user-facing message and a recommendation. Let the base class wrap unexpected ones.
- Pass the `CancellationToken` to every async call; no blocking calls, no static mutable state.
- If another widget already has similar logic, move it into `WidgetBase` or a shared helper (rule of two) and refactor both in the same change.
- Tests via `WidgetTestHarness`: descriptor shape, JSON round-trip, happy path, each expected failure, cancellation. Add the widget to the catalog in `docs/WIDGET_GUIDE.md`.
