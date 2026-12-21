---
paths:
  - "src/NeuRail.Web/**/*.cs"
  - "src/NeuRail.Infrastructure/**/*.cs"
  - "**/Dockerfile"
  - "**/compose*.yaml"
  - "**/docker-compose*.yml"
---
# Server and security rules (details: `docs/SECURITY.md`)
- Endpoints live under `/api/v1`, require authentication (fallback policy) and return typed results with ProblemDetails errors. No stack traces or internal messages outside Development.
- Data access goes through the workspace-scoped DbContext (global query filter). Never load a project, workflow, credential or file by id alone; another workspace's id returns 404.
- Validate size and shape at the edge: JSON `MaxDepth` 64; upload and import limits come from options.
- Secrets go only through the credential vault (Data Protection). Never log, return or export them; DTOs expose `hasSecret`, never the value.
- Server-side calls to user-supplied URLs go through the outbound request guard (SSRF rules).
- State-changing requests need antiforgery validation; auth cookies are HttpOnly, Secure, SameSite=Strict.
- Log with message templates and ids, never secrets, prompts or document contents. Security events go to the audit log.
- Every new endpoint gets integration tests for unauthenticated (401) and cross-workspace (404) access.
- Containers run as non-root with no secrets baked into the image.
