# Third-party notices

NeuRail is licensed under the Apache License 2.0 (see [LICENSE](LICENSE)). It uses the third-party packages listed below. Each licence was checked for the exact version added (`docs/DECISIONS.md` → Packages).

This is a stub: before the first release it becomes the full notices file, with the licence text of every package shipped with the app (`docs/SECURITY.md` §6).

| Package | Version | Licence | Shipped with the app |
|---|---|---|---|
| ASP.NET Core and Blazor: Microsoft.AspNetCore.Components (and .Authorization, .Forms, .Web, .WebAssembly, .WebAssembly.Authentication, .WebAssembly.Server), Microsoft.AspNetCore.Authorization, Microsoft.AspNetCore.Metadata, Microsoft.AspNetCore.App.Internal.Assets, Microsoft.JSInterop, Microsoft.JSInterop.WebAssembly | 10.0.16 | MIT | yes |
| ASP.NET Core Identity: Microsoft.AspNetCore.Identity.EntityFrameworkCore | 10.0.16 | MIT | yes |
| EF Core: Microsoft.EntityFrameworkCore (and .Abstractions, .Relational, .Sqlite, .Sqlite.Core), Microsoft.Data.Sqlite.Core | 10.0.16 | MIT | yes |
| SQLitePCLRaw.bundle_e_sqlite3, .core, .lib.e_sqlite3, .provider.e_sqlite3 (with the SQLite library, which is in the public domain) | 2.1.14 | Apache-2.0 | yes |
| Microsoft.Extensions.* (Configuration and its Abstractions, Binder, FileExtensions, Json; DependencyInjection and its Abstractions; DependencyModel; Diagnostics and its Abstractions; FileProviders.Abstractions, .Physical; FileSystemGlobbing; Http; Logging and its Abstractions; Options, Options.ConfigurationExtensions; Primitives; Validation) | 10.0.16 | MIT | yes |
| Microsoft.Extensions.Localization, .Abstractions | 10.0.1 | MIT | yes |
| Microsoft.Extensions.AI | 10.8.0 | MIT | yes |
| Microsoft.Extensions.AI.Abstractions, Microsoft.Extensions.AI.OpenAI | 10.11.1 | MIT | yes |
| OpenAI | 2.14.0 | MIT | yes |
| System.ClientModel | 1.15.0 | MIT | yes |
| System.IO.Packaging | 10.0.2 | MIT | yes |
| System.Memory.Data | 10.0.9 | MIT | yes |
| System.Numerics.Tensors | 10.0.10 | MIT | yes |
| OllamaSharp | 5.5.2 | MIT (licence file in the package) | yes |
| Anthropic | 13.25.0 | Apache-2.0 (its package also carries an MIT licence file for earlier contributions) | yes |
| MudBlazor | 9.14.0 | MIT | yes |
| PdfPig (UglyToad.PdfPig and its parts) | 0.1.16 | Apache-2.0 | yes |
| DocumentFormat.OpenXml, DocumentFormat.OpenXml.Framework | 3.5.1 | MIT | yes |
| Microsoft.Data.SqlClient, .Extensions.Abstractions, .Internal.Logging | 8.0.0 | MIT | yes |
| YamlDotNet | 18.1.2 | MIT | yes (server and browser: the ontology parser) |
| Microsoft.Data.SqlClient.SNI.runtime | 8.0.0 | Microsoft Software License Terms (licence file in the package; accepted by the owner, DEC-071) | yes |
| Microsoft.SqlServer.Server | 1.0.0 | MIT | yes |
| Microsoft.Bcl.Cryptography | 10.0.16 | MIT | yes |
| System.Configuration.ConfigurationManager, System.Security.Cryptography.Pkcs, System.Security.Cryptography.ProtectedData | 10.0.15 | MIT | yes |
| Microsoft.NET.ILLink.Tasks, Microsoft.NET.Sdk.WebAssembly.Pack, Microsoft.AspNetCore.Components.Analyzers, Microsoft.EntityFrameworkCore.Analyzers, Microsoft.EntityFrameworkCore.Design | 10.0.16 | MIT | no (build time) |
| Microsoft.CodeAnalysis.CSharp, Microsoft.CodeAnalysis.Common, Microsoft.CodeAnalysis.Analyzers | 5.0.0 | MIT | no (build time: the widget analyzer) |
| bunit | 2.15.2 | MIT | no (tests) |
| xunit.v3.mtp-off, xunit.runner.visualstudio | 4.0.3, 4.0.1 | Apache-2.0 | no (tests) |
| Microsoft.NET.Test.Sdk, coverlet.collector, Microsoft.AspNetCore.Mvc.Testing, Microsoft.Extensions.TimeProvider.Testing | 18.12.0, 10.1.1, 10.0.16, 10.11.1 | MIT | no (tests) |

The shipped rows list every package in the server's and the browser app's restore graph (`project.assets.json`, 2026-12-17), with the licence each package declares for that version.
