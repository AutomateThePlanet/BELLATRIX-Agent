---
name: bellatrix-api-project-structure
description: As-is snapshot of the BELLATRIX API test project (settings file, client setup, models, tests) plus the CREATE-vs-EDIT decision table. Ground every CREATE vs EDIT decision on it and refresh it whenever a test class, model or helper is added.
---

> **Project settings:** run `bellatrix config validate --json` and read `.bellatrix/config.json` before anything else.
> `{project.*}` below are the values of `domains.api.project` there (`{project.dir}` = the folder of
> `{project.path}`; `{project.rootPath}` = `{project.rootNamespace}` with `/` instead of `.`), and `{testCasesDir}` is
> `domains.api.testCasesDir`, else `testCasesDir`. If the file is missing or invalid, or has no api project,
> **stop and ask the user**, record the answer there and validate again. Never guess a project name or path.

> **Run rules (api tests):** one test process at a time. Before `dotnet test`, `mvn` or `gradle` check that no other test
> run is active (`tasklist` on Windows, `ps` elsewhere), wait and check again, and never kill a process you did not start.
> The API under test may need a local runtime and a free port: check the port first and start the API only the way the
> project does (for example in `TestsInitialize` or a `@BeforeAll`). Default: build, then hand off; run one targeted test
> only when the user asks.

{{> lang}}
