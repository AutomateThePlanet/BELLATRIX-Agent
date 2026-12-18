# Contributing to BELLATRIX Agent

Thanks for helping. This repository holds the `bellatrix` CLI (`src/Bellatrix.Cli`), its execution engine
(`src/Bellatrix.Execution`), the skill and agent templates `bellatrix init` scaffolds, and their tests. Please read the
[Code of Conduct](CODE_OF_CONDUCT.md) first.

## Build and test

You need the .NET 10 SDK (or newer). Windows is the primary platform: desktop automation needs WinAppDriver.

```bash
dotnet build BELLATRIX-Agent.sln
dotnet test tests/Bellatrix.Cli.Tests          # unit tests: no driver, browser, device or AI model needed
dotnet test tests/Bellatrix.Cli.E2E            # live E2E: every test is SKIPPED unless enabled (below)
```

CI (`.github/workflows/ci.yml`) runs the build and the unit tests on every pull request. A pull request must keep both
green.

## Golden files and fixtures

- **Scaffold golden files** (`tests/Bellatrix.Cli.Tests/Golden/`) pin the files `init` writes per agent and language.
  When you change a template or an emitter on purpose, regenerate them and review the diff:

  ```powershell
  $env:BELLATRIX_UPDATE_GOLDEN = "1"; dotnet test tests/Bellatrix.Cli.Tests; Remove-Item Env:\BELLATRIX_UPDATE_GOLDEN
  ```

- **Snapshot fixtures** (`tests/fixtures/snapshots/`) are produced by the real page-source parser. Regenerate them with
  `BELLATRIX_UPDATE_FIXTURES=1` the same way. `scripts/record-fixtures.ps1` re-records them from live drivers.

## Live end-to-end tests

The E2E suite runs the installed `bellatrix` (or `BELLATRIX_E2E_EXE`) as separate processes against real drivers.
It never starts or stops WinAppDriver, Appium or an emulator. Enable it per domain:

| Variable | Meaning |
|---|---|
| `BELLATRIX_E2E=1` | master switch |
| `BELLATRIX_E2E_DESKTOP=1` | desktop (WinAppDriver on `http://127.0.0.1:4723`, Windows Calculator) |
| `BELLATRIX_E2E_WEB=1` | web with a local browser driver (Chrome) |
| `BELLATRIX_E2E_WEB_REMOTE=1` | web through a Selenium server (`BELLATRIX_E2E_SELENIUM_URL`, default `http://localhost:4444`) |
| `BELLATRIX_E2E_MOBILE=1` | Android through Appium (`BELLATRIX_E2E_APK` = path to `ApiDemos-debug.apk`) |

`scripts/run-e2e.ps1` probes what is reachable, sets the matching variables and writes a report to `artifacts/e2e/`.

## Verification tracking

What BELLATRIX Agent supports is public; how far each combination has been verified is maintainer tracking and stays
out of the README, the NuGet README and the website.

- `docs/support-matrix.json`: the public fields (`languages`, `domains`, `agents`, `support`, `footnotes`) feed the
  README tables (`scripts/gen-readme-matrix.ps1`) and the website (`scripts/export-website-data.ps1`). The `internal`
  block holds a status and evidence per language × domain × agent cell (`READY`, `PARTIAL` until verified live in that
  agent, `MISSING (framework)`). Neither generator reads it, and the website export strips it.
- [docs/contributing/LIVE-VERIFICATION-CHECKLIST.md](docs/contributing/LIVE-VERIFICATION-CHECKLIST.md): manual live
  checks per agent (§A), per domain (§B) and the golden paths (§C).
- [docs/contributing/LANGUAGE-VERIFICATION-CHECKLIST.md](docs/contributing/LANGUAGE-VERIFICATION-CHECKLIST.md): checks
  that the code generated for each language compiles.
- [docs/contributing/conformance-report.md](docs/contributing/conformance-report.md): headless agent conformance results.
- [docs/contributing/RELEASE-CHECKLIST.md](docs/contributing/RELEASE-CHECKLIST.md): steps to cut a release, including
  the check that the tag serves the config schema before the release is published.

```powershell
powershell -File scripts\run-e2e.ps1                                  # live CLI E2E; skips what is not running
powershell -File scripts\agent-conformance.ps1 -Agent all -Language all -DryRun   # preview the agent probes
powershell -File scripts\agent-conformance.ps1 -Agent claude -Language csharp -Confirm  # PAID: runs your agent
powershell -File scripts\conformance-report.ps1                       # -> docs\contributing\conformance-report.md
```

`run-e2e.ps1` never starts or stops WinAppDriver, Appium or an emulator: a domain whose driver is not reachable is
reported as SKIPPED. The conformance harness refuses a real run without `-Confirm` because it invokes your AI agent's
model, which may consume paid or metered usage.

## Guard and drift tests

- **`PublicSafetyGuardTests`** fail when any tracked file contains a local machine path, a secret-shaped string, a link
  to a repository that is not public, or an email address outside `example.com`/`example.org`/`example.net` and
  `bellatrix.solutions`. The rules live in `tests/Bellatrix.Cli.Tests/guard-patterns.json`. Use public sample apps in
  examples (Windows Calculator, Notepad, https://demos.bellatrix.solutions/, ApiDemos) and placeholders such as
  `<path>` instead of real paths.
- **`HelpDriftTests`** keep the router, `bellatrix help --json`, the flags each handler reads, and every
  `bellatrix …` command shown in the templates and the README in sync. Add or change a verb or flag in its
  `CommandSpec` (`src/Bellatrix.Cli/Commands/*Commands.cs`), never only in a handler.
- **`SupportMatrixReadmeTests`** keep the README and NuGet README support tables equal to the public fields of
  `docs/support-matrix.json`, and keep verification-status wording out of the public docs. Edit the JSON, then run
  `powershell -File scripts/gen-readme-matrix.ps1` (`-Check` verifies without writing).
- **`ConformanceConfigTests`** keep `scripts/conformance/agents.json` and `languages.json` equal to the CLI's own
  agent and language lists.

## Adding an AI agent

The agent list is data-driven: never hard-code a list of agents elsewhere.

1. Verify the agent's formats from its **official documentation**: instruction file(s) and import syntax, skills path,
   subagent path and frontmatter (including how to restrict tools to read-only + shell), delegation syntax, headless
   command, MCP config file, and repo markers. Put the URLs in the pull request.
2. Add an `AgentEmitter` subclass in `src/Bellatrix.Cli/Scaffolding/Emitters/ProviderEmitters.cs` (placement and
   frontmatter only — content stays provider-neutral in `Templates/`) and register it in
   `AgentSelection.All` (`src/Bellatrix.Cli/Scaffolding/AgentSelection.cs`).
3. Add the agent to `scripts/conformance/agents.json` (verified headless invocation, docs URLs, the paid-usage `cost` note) and to
   `docs/support-matrix.json` (`agents[]`, plus one `internal.cells` entry per language × domain, `PARTIAL` until
   verified live), then regenerate the README tables.
4. Add a golden-file case (`ScaffoldTargetTests.Golden_PerAgentDesktopLayout`), auto-detect markers, and a section in
   `docs/contributing/LIVE-VERIFICATION-CHECKLIST.md` §A.
5. Respect the `init` contract (see [docs/architecture.md](docs/architecture.md)): never rewrite a human-owned file
   beyond one line or one marked block, one manifest per agent, no MCP server registration.

## Adding a language layer

1. Add `src/Bellatrix.Cli/Templates/lang/<language>/<domain>/…` files next to the language-agnostic
   `Templates/core/<domain>/…` parts. A core template includes the whole language file at a `{{> lang}}` line, or one
   `<!-- lang:<section> -->` section at each `{{> lang:<section>}}` line (see `TemplateCatalog`).
2. Add the language to `LanguageSelection.Known` (and to `Limits` for any domain the framework does not cover), to
   `scripts/conformance/languages.json`, and to `docs/support-matrix.json` (`languages[]`, `support[]` and the
   `internal` rows and cells).
3. Every framework API a template mentions must exist in that framework's current source. Generate a sample project
   from the templates and make sure it **compiles**; see
   [docs/contributing/LANGUAGE-VERIFICATION-CHECKLIST.md](docs/contributing/LANGUAGE-VERIFICATION-CHECKLIST.md).
   `scripts/template-api-check.ps1` checks the API names automatically against the refs pinned in
   `framework-pins.json` (add the language to `tools/Bellatrix.TemplateApiCheck/rules.json` and to the pin file).
   For the `api` domain, `scripts/api-compile-smoke.ps1` (CI: the `api-compile-smoke` workflow) goes further: it builds the
   code examples of the emitted api skills against the pinned frameworks. A code block in an api template that declares a
   type or shows complete test methods is compiled, so it needs its own `using`/`import` lines; see the script header for
   how blocks are classified.

## Pull requests

- One topic per pull request; describe what changed and how you verified it.
- Add or update tests with every behavior change, and update `CHANGELOG.md` under an `Unreleased` heading.
- Do not commit generated folders (`bin/`, `obj/`, `artifacts/`, `.bellatrix/`).

## License

By contributing, you agree that your contributions are licensed under the [Apache License 2.0](LICENSE).
