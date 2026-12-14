# NeuRail

Visual AI workflows on a pure .NET stack: drag widgets onto a canvas, link them, run them, and get documents, decks and data.

NeuRail is an open-source (Apache-2.0), Flowise-style workflow builder built with .NET 10 and Blazor. Drop **widgets** (document loaders, prompt templates, LLMs, outputs…) onto a canvas, connect them, set their properties and run the chain. It is designed to run on Windows, macOS, Linux or Docker, on your own machine or (in a later iteration) in the cloud, and to work with local models (Ollama) as well as hosted ones.

**Status:** pre-alpha. Current iteration: Iteration 1 (foundation and "Hello World"); see [docs/iteration](docs/iteration/README.md) for its status.

## Principles
Extensible by design (new widgets without touching the core) · secure by default · sovereign AI (local LLMs, no telemetry) · human-readable import/export · cross-platform · small, well-tested code. Full list: [docs/PRINCIPLES.md](docs/PRINCIPLES.md).

## Quick start
Run it locally with the [.NET 10 SDK](https://dotnet.microsoft.com/download). NeuRail serves only HTTPS, with the .NET development certificate for now; trust it once per machine:
```bash
dotnet dev-certs https --trust
dotnet run --project src/NeuRail.Web     # then open https://localhost:7080
```
The first visit asks you to create the administrator account. Then you can add projects (shown as tiles or a list, each with an optional category), upload `.md` and `.txt` files to a project (its settings menu → Files), add credentials (Echo works offline; [Ollama](https://ollama.com) for local models; any OpenAI-compatible server), switch between the light and dark themes, and use the settings menu (the gear) for **Security** (a username, your password) and **Profile** (your name, phone, date of birth and email). Data is kept in `src/NeuRail.Web/App_Data`; delete that folder to start over.

The workflow editor arrives later in Iteration 1, and so does Docker (`docker compose up --build`, over HTTPS with a self-signed certificate).

### Email
NeuRail emails 6-digit codes to confirm your address, to change your password and for **Forgot password?** on the sign-in page. While you develop (`dotnet run`), the mail is written to `src/NeuRail.Web/App_Data/mail` as `.eml` files: open the newest one to read the code. To send real mail, give NeuRail an SMTP server, for example with environment variables:
```bash
Flowchemy__Mail__Host=smtp.example.com
Flowchemy__Mail__Port=587                                  # STARTTLS; port 465 isn't supported
Flowchemy__Mail__UserName=neurail@example.com
Flowchemy__Mail__Password=...                              # never in a file under version control
Flowchemy__Mail__From="NeuRail <neurail@example.com>"
```
Codes go only to a confirmed email: confirm yours once under the gear → **Profile**. Without a mail server, the email can still be changed there with your password; it stays unconfirmed.

## Documentation
| Doc | What's in it |
|---|---|
| [Architecture](docs/ARCHITECTURE.md) | layers, contracts, extension points |
| [Widget guide](docs/WIDGET_GUIDE.md) | how to build your own widget |
| [Workflow file format](docs/WORKFLOW_FORMAT.md) | import/export JSON and issue codes |
| [Security](docs/SECURITY.md) | security baseline, reporting vulnerabilities, licence policy |
| [Conventions](docs/CONVENTIONS.md) | code, tests, coverage, git |
| [Decisions](docs/DECISIONS.md) · [Roadmap](docs/ROADMAP.md) | why things are as they are, and what's next |
| [Playbook](docs/PLAYBOOK.md) | how this repo is developed with Claude Code |

## Contributing
Widgets are the easiest way in: see the [widget guide](docs/WIDGET_GUIDE.md). A full contributing guide arrives with Iteration 1.

## Licence
[Apache-2.0](LICENSE) (DEC-012). Third-party notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

NeuRail's user experience is inspired by [Flowise](https://github.com/FlowiseAI/Flowise) (Apache-2.0). No Flowise code or assets are used.
