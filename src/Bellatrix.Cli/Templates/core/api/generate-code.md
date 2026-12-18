---
name: bellatrix-api-generate-code
description: Skill for generating or editing BELLATRIX API test code (requests, assertions, models, tests). When the user names SPECTRA test cases (TC-ID) it reads the test case, writes the test with its TC-ID marker and updates automated_by.
---

# Generate API Test Code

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

Generate production-ready BELLATRIX API tests. This skill both **creates new files** and **edits existing ones**. There is no `bellatrix api` command and no live session: every endpoint, request field and expected value comes from what the user gave you (the test case, an OpenAPI/Swagger document or API docs in the repository, existing tests, or a response the user pasted). **Never invent an endpoint, a field or an expected value.** If one is missing, ask the user.

{{> lang:target}}
---

## CRITICAL: Read Reference Documentation First

**BEFORE generating any code**, load these skills:

| Skill | Content |
|-------|---------|
| `bellatrix-api-project-structure` | **As-is tree of the test project: ground every CREATE vs EDIT decision here** |
| `bellatrix-api-client-and-config` | Settings file, client, base URL, timeouts, retries, base test class |
| `bellatrix-api-requests` | GET/POST/PUT/DELETE, headers, bodies, authentication |
| `bellatrix-api-assertions` | Status, headers, content type, body, schema, timing |
| `bellatrix-api-bdd-logging` | What the log shows and how to extend it |
| `bellatrix-api-test-lifecycle` | Test classes, attributes, hooks, categories |
| `bellatrix-api-data-driven-tests` | Test data, parameterized tests, models |
| `bellatrix-api-recipes` | Complete test examples |

---

## Step 1: Scan the Existing Project

Start with `bellatrix-api-project-structure`, then confirm on disk:

1. Does a test class for this feature area exist? **Edit** it (append test methods); otherwise **create** one.
2. Does a model for the request or response body exist? **Reuse** it; add missing properties; create only when missing.
3. Is the settings file, the base test class and the TC-ID marker (see below) already in place? Reuse them, create what is missing.

When editing: read the whole file first, keep existing code and style, append at the end.

## Step 2: Write the Test

- One behaviour per test method; name it `Action_Condition_ExpectedResult`.
- The request goes first, then one or more assertions from `bellatrix-api-assertions`. Prefer the BELLATRIX assertions (they retry nothing but log in BDD style and run the assertion hooks) over bare framework asserts when one exists.
- Expected values come from the test case or the API docs, never from a guess.
- Keep tests independent: a test that creates data removes it or uses unique data.

## Step 3: SPECTRA Test Cases (TC-ID)

When the user names SPECTRA test cases (`TC-101`, a suite, "automate this test case"), run this loop **once per test case, one at a time**.

### 3a. Read the test case

```
read {testCasesDir}/{suite}/TC-{id}.md
```

Extract `id`, `title` (becomes the method name), `priority` (`high` → Smoke, `medium`/`low` → Regression), `component`, `tags`, `source_refs`, `criteria`, **Preconditions**, **Steps** and **Expected Result**. For a suite: `spectra list --suite {suite} --output-format json`, skip cases that already have `automated_by`, and take the rest one by one.

Map the steps to requests and the expected results to assertions:

| SPECTRA text | API test code |
|--------------|---------------|
| "Send a GET request to {resource}" | a GET request for `{resource}` |
| "Create / submit {thing} with {data}" | a POST request with a body built from `{data}` |
| "Update / delete {thing}" | a PUT / DELETE request |
| "The response status is {n}" | a status-code assertion |
| "The response contains {text}" | a content assertion |
| "The {header} header is {value}" | a response-header assertion |
| "The response matches the {x} schema" | a schema assertion |
| "The response arrives within {n} s" | a response-time assertion |

If a step or an expected value cannot be mapped (unknown endpoint, no example response), **ask the user**; do not guess.

### 3b. Write the test with the TC-ID marker (MANDATORY)

Every generated test method carries the project's TC-ID traceability marker referencing the test case ID. It is pure metadata, not the test framework's data-driven feature, and SPECTRA's coverage scanner detects it. **One test case = one test method**, even when two cases differ only in data; never put two TC-IDs on one method.

{{> lang:traceability}}
### 3c. Update the test case: `automated_by`

Add or update `automated_by` in the YAML frontmatter of `{testCasesDir}/{suite}/TC-{id}.md` with the path of the test file:

{{> lang:automated-by}}
Then rebuild the SPECTRA index (and, when asked, check the coverage):

```bash
spectra index --suite {suite}
spectra ai analyze --coverage --output-format json
```

SPECTRA's coverage scanner also finds the marker through `scan_patterns` in `spectra.config.json`, so the link works even before `automated_by` is edited:

{{> lang:scan-pattern}}
## Step 4: Build

{{> lang:build}}
## Step 5: Hand Off

After the build succeeds, **stop**: post a short summary (test cases automated, files created or edited, the command to run, assumptions) and wait for the user. Do not enter a fix-and-retry loop; fix on concrete feedback. If the user asks you to run the test, follow the run rules above.

{{> lang:summary}}
