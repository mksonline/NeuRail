# NeuRail

Visual AI workflows on a pure .NET stack: drag widgets onto a canvas, link them, run them, and get documents, decks and data.

NeuRail is an open-source (Apache-2.0), Flowise-style workflow builder built with .NET 10 and Blazor. Drop **widgets** (document loaders, prompt templates, LLMs, outputs…) onto a canvas, connect them, set their properties and run the chain. It is designed to run on Windows or Linux, directly or in Docker, on your own machine or (in a later iteration) in the cloud, and to work with local models (Ollama) as well as hosted ones.

**Status:** pre-alpha. Iterations 1 (foundation and "Hello World"), 2 (data: chat over your documents, tables, charts and ontologies), 3 (creative: a live terminal with pause and step, kept and reusable artifacts, documents, presentations, doodle videos and narration), 4 (hardening: safer widgets, sensitive columns, problems shown while you edit), 5 (one contract per database engine, Excel sheets as tables, and ontologies drawn and edited as a graph), 6 (every table and file describes itself, edits to that hold when the data changes, and joined tables from a Data Map) and 7 (Claude, agents that use your tools and ask before they change anything, a lead with helpers, and problems that read the same everywhere, some with a one-click fix) are done; see [docs/iteration](docs/iteration/README.md) for what comes next.

## Principles
Extensible by design (new widgets without touching the core) · secure by default · sovereign AI (local LLMs, no telemetry) · human-readable import/export · cross-platform · small, well-tested code. Full list: [docs/PRINCIPLES.md](docs/PRINCIPLES.md).

## Quick start
### With Docker
```bash
docker compose up --build     # then open https://localhost:7080
```
- On first start NeuRail creates a self-signed certificate in its data volume, so the browser warns once: accept it, or use your own certificate (below).
- Plain http://localhost:5080 only redirects to HTTPS.
- Data lives in the `neurail-data` volume (`/data` in the container): the database, keys, uploaded files, mail and the certificate. `docker compose down` keeps it; `docker compose down --volumes` starts over.
- The ports listen on this computer only: until the first account exists, whoever opens `/setup` becomes the administrator. To serve other computers, create that account first, then remove `127.0.0.1:` from the ports in `compose.yaml`.
- A local [Ollama](https://ollama.com) on the host is reachable from the container at `http://host.docker.internal:11434`. Other addresses on your computer or network are blocked for server-side calls; allow one with `Flowchemy__Network__AllowedPrivateEndpoints__1: host:port`, as the comments in `compose.yaml` show.
- Your own certificate: mount a PKCS#12 file and point to it, as the comments in `compose.yaml` show (`Flowchemy__Https__CertificatePath`, `Flowchemy__Https__CertificatePassword`). Keep the password in an `.env` file or your secret store, never in `compose.yaml`.
- The container runs as a non-root user and checks its own health over HTTPS (`docker ps` shows `healthy`).

### With the .NET SDK
Run it with the [.NET 10 SDK](https://dotnet.microsoft.com/download). NeuRail serves only HTTPS, here with the .NET development certificate; trust it once per machine:
```bash
dotnet dev-certs https --trust
dotnet run --project src/NeuRail.Web     # then open https://localhost:7080
```
Data is kept in `src/NeuRail.Web/App_Data`; delete that folder to start over.

### First steps
The first visit asks you to create the administrator account. Then:
- add projects (tiles or a list, each with an optional category) and upload files to them;
- add assistants (Echo works offline; Ollama for local models; Claude with your own API key; any OpenAI-compatible server) and keep their keys in Credentials, the vault;
- open a workflow, drag widgets from the panel onto the canvas, link them and run the chain; or start from a template in the Marketplace;
- see past runs under Executions, and use the gear for **Security**, **Profile** and the light and dark themes.

### Email
NeuRail emails 6-digit codes to confirm your address, to change your password and for **Forgot password?** on the sign-in page. Without a mail server, the mail is written as `.eml` files to `src/NeuRail.Web/App_Data/mail` under `dotnet run`, or to `/data/mail` in the container (`docker compose exec neurail ls /data/mail`): open the newest one to read the code. To send real mail, give NeuRail an SMTP server, for example with environment variables:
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
| [Architecture](docs/ARCHITECTURE.md) | the map: layers, contracts, extension points; detail in [docs/architecture](docs/architecture) and a note per project (`src/NeuRail.*/README.md`) |
| [Widget guide](docs/WIDGET_GUIDE.md) | how to build your own widget |
| [Agents](docs/help/agents.md) | how to let a model use your tools, and what it asks you first |
| [The Claude demo](docs/help/claude-demo.md) | three ready-made workflows on Claude: Claude in a Hub, an agent with tools, a lead with helpers; you add your key |
| [Runs and history](docs/help/runs-and-history.md) | what happens to a run when you close the page, what Executions says, and how to compare and restore versions |
| [The ontology map](docs/help/ontology-map.md) | how to draw what your data means, for the people who use NeuRail |
| [Workflow file format](docs/WORKFLOW_FORMAT.md) | import/export JSON and issue codes |
| [Security](docs/SECURITY.md) | security baseline, reporting vulnerabilities, licence policy |
| [Conventions](docs/CONVENTIONS.md) | code, tests, coverage, git |
| [Decisions](docs/DECISIONS.md) · [Roadmap](docs/ROADMAP.md) | why things are as they are (one file per decision in [docs/decisions](docs/decisions)), and what's next |
| [Playbook](docs/PLAYBOOK.md) | how this repo is developed with Claude Code |

## Contributing
See [CONTRIBUTING.md](CONTRIBUTING.md). Widgets are the easiest way in: see the [widget guide](docs/WIDGET_GUIDE.md).

## Licence
[Apache-2.0](LICENSE) (DEC-012). Third-party notices: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

NeuRail's user experience is inspired by [Flowise](https://github.com/FlowiseAI/Flowise) (Apache-2.0). No Flowise code or assets are used.
