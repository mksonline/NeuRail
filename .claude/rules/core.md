---
paths:
  - "src/NeuRail.Core/**/*.{cs,csproj}"
  - "src/NeuRail.Engine/**/*.{cs,csproj}"
---
# Core and Engine rules
These projects are the platform contract: every widget and every community package depends on them.

- Before changing a public API, check whether a new implementation of an existing contract would do. Prefer additive, backward-compatible changes.
- For any breaking change: give the reason in the iteration doc ("Core and boilerplate changes"), add a decision (`docs/decisions/DEC-NNN.md` and its row in `docs/DECISIONS.md`), update `docs/ARCHITECTURE.md` and `docs/WIDGET_GUIDE.md`, and migrate every widget in the same change.
- `NeuRail.Core` stays WASM-safe: no ASP.NET Core, EF Core, UI or provider SDK references. An architecture test enforces this.
- Changes to the workflow model or serializer keep old files importable: bump `formatVersion` only with a migration and a test that imports a fixture from the previous version.
- Public types are `sealed` unless designed for inheritance; types designed for inheritance document what overriders must do.
- Coverage gates here are the highest in the repo (`docs/CONVENTIONS.md`).
