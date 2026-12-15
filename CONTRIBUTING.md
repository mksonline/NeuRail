# Contributing to NeuRail

Thank you for helping. NeuRail is Apache-2.0; by sending a pull request you agree that your contribution is licensed the same way.

## Ways in
- **A widget** is the easiest start: a class that derives from `WidgetBase`, declares its ports and properties with attributes, and does its work in `ExecuteCoreAsync`. The UI and the workflow JSON follow from the attributes. Read [the widget guide](docs/WIDGET_GUIDE.md), including **What a widget may not do**: the build fails (NR1001–NR1005) when a widget uses the network, files, processes or the environment directly instead of `IWidgetContext`.
- **A bug report or idea**: open an issue with the steps, what you expected and what happened. For a security problem, don't open an issue: see [SECURITY.md](docs/SECURITY.md#reporting-a-vulnerability).
- **Docs**: the living docs in `docs/` describe the current state; fixes are welcome.

## Set up
1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download) (Docker is optional).
2. Clone and run:
   ```bash
   git clone https://github.com/mksonline/NeuRail.git
   cd NeuRail
   dotnet dev-certs https --trust          # once per machine
   dotnet run --project src/NeuRail.Web    # https://localhost:7080
   ```
3. Before you send a change, run the full check: build with warnings as errors, every test, and the coverage gates.
   ```bash
   dotnet run scripts/check.cs
   ```
   Stop the running app first: it locks `src/NeuRail.Web/bin`.

## How the code is organized
- `src/NeuRail.Core` is the SDK (model, widget contracts, serialization, validation) and stays free of ASP.NET Core and EF Core. Other projects extend it; they don't change it. See [the architecture](docs/ARCHITECTURE.md).
- One class per widget, one folder per category, in `src/NeuRail.Widgets`.
- Tests mirror the source projects under `tests/`; shared fakes and the widget test harness are in `tests/NeuRail.TestKit`.

## Rules for a pull request
- **Extend, don't modify.** A change to a public type in `NeuRail.Core` needs a reason in [DECISIONS.md](docs/DECISIONS.md); talk to the maintainer first.
- **Secure by default.** Every endpoint authorized and scoped to the caller's workspace, input validated and size-limited, secrets never in logs, responses or exports ([SECURITY.md](docs/SECURITY.md)).
- **Everything round-trips.** Whatever a user can configure saves to the workflow JSON and imports back unchanged, with a test ([WORKFLOW_FORMAT.md](docs/WORKFLOW_FORMAT.md)).
- **Tests**: xUnit v3, NSubstitute and bUnit; names like `Method_Scenario_ExpectedResult`; deterministic (no real network, clock or randomness). Never skip or weaken a test to get green.
- **XML doc comments** on every public type and member; update the docs your change touches.
- **Packages**: ask first. Every package needs a licence check of the exact version and a row in DECISIONS → Packages. Not accepted: GPL or AGPL code, Moq, FluentAssertions 8 or later, AutoMapper 15 or later, MediatR 13 or later.
- **Cross-platform**: no OS-specific APIs or hard-coded path separators. CI builds and tests on Linux, Windows and macOS.
- **Commits** follow [Conventional Commits](https://www.conventionalcommits.org): `feat(widgets): add the CSV loader`, `fix(engine): …`, `docs: …`. Never commit secrets, databases or `App_Data`.

More detail: [CONVENTIONS.md](docs/CONVENTIONS.md).

## What CI checks
Every push and pull request runs `.github/workflows/ci.yml`:
- build and tests on Linux, Windows and macOS;
- the full check with the coverage gates on Linux;
- a Docker build that starts the container and probes it over HTTPS.

`codeql.yml` adds CodeQL code scanning for C#. Dependabot proposes updates for NuGet packages, GitHub Actions and the Docker base images.
