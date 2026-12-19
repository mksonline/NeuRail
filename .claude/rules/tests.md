---
paths:
  - "tests/**/*.{cs,csproj}"
  - "tests/**/*.flowchemy.json"
---
# Test rules
- xUnit v3 `Assert`, NSubstitute for test doubles, bUnit for components, `WebApplicationFactory` for API and security tests. No FluentAssertions, no Moq.
- Name tests `Method_Scenario_ExpectedResult`; arrange-act-assert; one behaviour per test.
- Deterministic only: no real network, clock or randomness. Use `TimeProvider`, the Echo chat client and the fakes in `NeuRail.TestKit`.
- Test projects mirror source projects and folders; shared fixtures (sample `.flowchemy.json` files) live in `NeuRail.TestKit`.
- Tests are written in test passes, not with every small change. Security code, bug fixes and workflow JSON round-trips are the exceptions. See `docs/CONVENTIONS.md` § Tests and coverage (DEC-039).
- Never weaken an assertion, skip a test or delete one to get green. Fix the code or ask.
- Coverage exclusions only via `[ExcludeFromCodeCoverage(Justification = "...")]` for generated or bootstrap code.
