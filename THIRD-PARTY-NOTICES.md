# Third-party notices

NeuRail is licensed under the Apache License 2.0 (see [LICENSE](LICENSE)). It uses the third-party packages listed below. Each licence was checked for the exact version added (`docs/DECISIONS.md` → Packages).

This is a stub: before the first release it becomes the full notices file, with the licence text of every package shipped with the app (`docs/SECURITY.md` §6).

| Package | Licence | Shipped with the app |
|---|---|---|
| Microsoft.Extensions.AI.Abstractions | MIT | yes |
| Microsoft.Extensions.DependencyInjection.Abstractions | MIT | yes |
| Microsoft.Extensions.Logging.Abstractions | MIT | yes |
| Microsoft.Extensions.DependencyInjection | MIT | no (test kit) |
| xunit.v3.mtp-off, xunit.runner.visualstudio | Apache-2.0 | no (tests) |
| Microsoft.NET.Test.Sdk, coverlet.collector | MIT | no (tests) |
| PdfPig (UglyToad.PdfPig and its parts) | Apache-2.0 | yes |
| DocumentFormat.OpenXml, DocumentFormat.OpenXml.Framework | MIT | yes |
| Microsoft.CodeAnalysis.CSharp, Microsoft.CodeAnalysis.Common, Microsoft.CodeAnalysis.Analyzers | MIT | no (build time: the widget analyzer) |
