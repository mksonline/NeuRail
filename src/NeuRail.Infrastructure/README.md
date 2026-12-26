# NeuRail.Infrastructure

**Purpose.** Everything that touches storage or the outside world: EF Core with SQLite and its migrations, workspace scoping, the secret vaults, document stores, the file and artifact stores, document parsers and writers, search indexes, tables and QueryGuard, ontologies, media rendering, credential kinds and LLM providers, the outbound request guard, the audit log, mail and tools. Map: `docs/ARCHITECTURE.md` §7; detail: `docs/architecture/server.md`; security: `docs/SECURITY.md`.

**Entry points.**
- `InfrastructureServiceCollectionExtensions.AddNeuRailInfrastructure`.
- `Data/NeuRailDbContext.cs` (tables, workspace query filters) and `Data/Migrations/`.
- `Vaults/`, `Credentials/`, `Network/` (outbound guard), `Audit/AuditLog.cs`, `Artifacts/`, `Tables/` (`Engines/`: one class per database engine; `TableFileReader`: CSV files and Excel sheets), `Descriptions/` (what NeuRail knows by itself of each table or file, and what people said about it), `Ontologies/`.

**Invariants.**
- Every workspace-owned table has the workspace query filter; nothing reads across workspaces.
- Secrets are encrypted with Data Protection, one purpose per vault, and never logged, returned to the browser or exported.
- Every server-side call to a user-supplied URL goes through the outbound guard.
- A Claude call uses its credential's own key and address, never what the server's environment holds (`ClaudeCredentialKind`, DEC-137).
- A model's connection is an assistant; its key is a credential of the vault (an `ApiKeys` row). Open one only through `Credentials/ModelConnections`: it checks that the secret may go to the assistant's host before it decrypts it (R10.3, DEC-171). `Credentials/VaultMove` moves the rows of earlier versions at start-up; the `Credentials` table keeps database connections.
- A widget learns about a tool, or runs it, only through `ToolCatalog`: tools on, confirmed by the project, unchanged since (DEC-139).
- Audit rows hold ids, hashes and statuses: no names, values or content (DEC-111, DEC-112).
- Only an engine's own class names its engine; everything else asks `DatabaseEngine` (DEC-128, `DatabaseEngineTests`).
- Under an ontology no query runs before its engine has said that all it reads is confirmed (`DatabaseEngine.FirstUnconfirmed`, DEC-131).
- A `SourceDescription` holds names, types and tags, never a value; tags only add, and a read stops when they can't be read (DEC-132).
- A column is found for masking loosely, for showing exactly; when a read doesn't say which column it gives, it is masked (`LoweredColumns`, DEC-133).
- A run gets a named ontology only through `WorkspaceOntologies`, which lays its sources' edits in; reading `OntologyRecord.Document` for a run would skip what a source hid (DEC-134).
- No ASP.NET Core HTTP types and no Engine reference (`DependencyRulesTests`).
- Schema changes are migrations: `dotnet tool run dotnet-ef migrations add <Name> --project src/NeuRail.Infrastructure`.

**Tests to run.** `dotnet test tests/NeuRail.Infrastructure.Tests` (folders mirror the namespaces; SQL Server errors are recorded, so no server is needed).
