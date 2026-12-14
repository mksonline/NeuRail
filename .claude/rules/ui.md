---
paths:
  - "src/NeuRail.Web.Client/**"
  - "src/NeuRail.Web/**/*.razor"
  - "src/NeuRail.Web/**/*.razor.cs"
  - "src/NeuRail.Web/wwwroot/**"
---
# Blazor UI rules
- The editor runs as WebAssembly. Nothing secret lives in the client: no API keys, no credential values, no references to server-only projects.
- Render widgets from `WidgetDescriptor`s. Never add widget-specific markup; add a property editor, node renderer or output renderer through the UI registries (`docs/ARCHITECTURE.md` → Extension points).
- Use MudBlazor components and the shared `MudTheme`; component styles go in `.razor.css`. MudBlazor needs an interactive render mode, so static SSR pages (account pages) use plain markup styled to match.
- Canvas performance: no re-render per pointer move; CSS transforms for pan and zoom; `@key` on node lists; `ShouldRender` where it helps.
- JavaScript interop only in the canvas module and the keyboard-shortcuts module (`wwwroot/js/shortcuts.js`, used through `FocusShortcut`, DEC-035).
- Never render untrusted text with `MarkupString`. LLM output and document text are untrusted.
- Accessible by default: labelled inputs; keyboard access to the panel, canvas commands and dialogs.
- Keep logic out of `.razor` markup (code-behind or services) so bUnit tests can cover it.
- For new pages, layouts and visual polish, use the Frontend design skill when the session lists it. The owner's Figma design and the MudBlazor theme still win.
