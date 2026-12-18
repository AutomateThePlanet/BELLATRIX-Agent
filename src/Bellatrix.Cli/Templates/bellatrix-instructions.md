# BELLATRIX Automation (model-free CLI)

> Scaffolded by `bellatrix init`. This is the single BELLATRIX instruction fragment
> for this repo, loaded by your AI agent from its own instructions location. Edit your
> own automation notes elsewhere — re-running `bellatrix init` may refresh this file
> (it skips files you have edited; use `--regenerate` to force a refresh).

<!-- bellatrix:domain=desktop,web,mobile -->
Drive UI automation with the **`bellatrix <domain> <verb>`** CLI. It runs no model and
holds no credentials — all inference is yours. The driver, browser server, or device
is the user's to run; never start, stop, or probe it (if a command returns a
connection error, ask the user to start it). Output is always JSON — the success JSON
is the contract. Sessions persist across invocations by id (no daemon); always
`close-session` when done.
<!-- /bellatrix:domain -->

## Project settings: read `.bellatrix/config.json` first

The skills contain no project names or paths. Before you build, write code or read a test
case, run `bellatrix config validate --json` and read `.bellatrix/config.json`:

- `domains.<domain>.project`: `path` (the project file), `name`, `rootNamespace` (C#
  namespace / Java base package; may be null) and `buildCommand` (compiles without running
  tests, from the repository root).
- `domains.<domain>.testCasesDir`, else `testCasesDir`: the test-case folder;
  a test case is `{testCasesDir}/{suite}/TC-{id}.md`.

In the skills, `{project.path}`, `{project.name}`, `{project.rootNamespace}` and
`{project.buildCommand}` are those values, `{project.dir}` is the folder that holds
`{project.path}`, `{project.rootPath}` is `{project.rootNamespace}` with `/` instead of `.`
(Java source folders), and `{testCasesDir}` is the test-case folder. Never guess them.

**If the file is missing or invalid, or the domain has no project: stop and ask the user**
which test project to use (`bellatrix config show --json` lists what is recorded). Then
write the answer into `.bellatrix/config.json` (or have the user run
`bellatrix init --project <domain>=<path>`) and run `bellatrix config validate --json` again.
The file is the user's and is committed; change only what the user confirmed.

<!-- bellatrix:domain=desktop,web,mobile -->
## MANDATORY: delegate UI-state reads (Context Economy)

Never read a full UI tree into this context: never `snapshot --inline`, never `get-page-source`,
never an inline screenshot, never a snapshot file. The CLI blocks those calls with `context_guard`;
the main agent never passes `--allow-large`. Capture a snapshot, which returns only a compact reference
(the saved file's `path`, counts and a `summary`), then resolve **every** locator through the domain's
isolated **locator-specialist** subagent (`bellatrix-<domain>-locator-specialist`):

- Send `{ "description", "snapshotPath", "session", "domain" }`; optional `hints` (`near`, `containerRef`,
  `allowBrittle`) and `rejected` (below). It returns one small JSON object:
  `{ "ref"?, "domain", "candidates": [{ "kind", "value", "shadowPath"?, "stability", "signal" }], "lacked", "note"? }`,
  at most 3 candidates, best first.
- Use `candidates[0]` and write it into the page object. Do not keep the other candidates.
- After a live miss (element not found, wrong element), delegate again with
  `"rejected": ["<the value that failed>"]`. Never invent a selector and never re-read the snapshot yourself.
- `"lacked": true`: ask the user (or the caller) for a hint or a region of the page. Never guess.
- A candidate with `shadowPath` (web, open shadow DOM): pass it to every element verb as
  `--shadow-path '<the shadowPath as a JSON array>'`.
- If your agent has no subagents (whenever delegation is unavailable), run the specialist's steps yourself and apply the same rules to the result:
  web: `bellatrix web find … --max 5 --json`, pick one ref, then `bellatrix web locator --session <s> --ref <nK> --json`;
  desktop and mobile: `bellatrix <domain> find --session <s> --snapshot <path> … --json`. Never open the snapshot file yourself.
<!-- /bellatrix:domain -->

<!-- bellatrix:domain=desktop -->
## Desktop domain (`bellatrix desktop <verb>`)

Drives Windows apps over WinAppDriver/NovaWindows (default driver
`http://127.0.0.1:4723`). Locator specialist: **`bellatrix-desktop-locator-specialist`**.
Narrow query: `bellatrix desktop find --session <s> --snapshot <path> --name "Login" --json`
(also `--automation-id`, `--control-type`, `--grep <regex>`, `--interactive-only`).

### Canonical flow

1. `bellatrix desktop list-apps --json`
2. `bellatrix desktop start-session --app <name> --session <s> --json` → real sessionId
3. (splash?) `bellatrix desktop reattach-session --session <s> --window-title "<main>" --json`
4. `bellatrix desktop snapshot --session <s> --json` → `{ path, elementCount, summary }`
5. resolve the XPath via the locator specialist and use `candidates[0]`
6. interact: `click` / `type-text` / `clear` / `get-text` / `get-attribute` / `is-visible` / `is-enabled`
   (all take `--session <s> --locator "<xpath>"`, legacy `--xpath` also works; `type-text` also `--text "…"`;
   `get-attribute` also `--attribute <name>`)
7. re-snapshot after navigation; then `bellatrix desktop close-session --session <s> --json`

### Verbs

`start-session`, `list-apps`, `attach-window`, `reattach-session`, `close-session`,
`list-sessions`, `get-title`, `maximize`, `get-page-source` (guarded, never for the main agent), `snapshot`, `find`,
`take-screenshot`, `click`, `type-text`, `clear`, `get-text`, `get-attribute`,
`is-visible`, `is-enabled`.
(`get-view-snapshot`→`snapshot` and `query-snapshot`→`find` remain as aliases.)
`take-screenshot` saves a PNG under `.bellatrix/screenshots/` → `{ path, width, height }` (`--out <file>` picks the file).
Every verb's flags and output: `bellatrix desktop help --json`.

### Locator hierarchy (desktop PascalCase UIA)

1. `//*[@AutomationId='loginBtn']` (most stable)
2. `//Button[@Name='Login']`
3. `//<ControlType>[@Name='…']` using the `ControlType` snapshot key
4. `//<Tag>[@ClassName='…']` (last resort)

Never use dynamic AutomationIds or generated ClassNames.

### Skills & agents

- Skills `bellatrix-desktop-*` — components, locators & waits,
  page objects, test structure & lifecycle, validations & assertions, app services,
  recipes, project structure, code generation, execute-scenario, and the SPECTRA
  bridges (automate-spectra-test, execute-spectra-test).
- Agent `bellatrix-desktop-system-tests-generator` — end-to-end desktop test
  generation with SPECTRA TC-ID traceability.
- Subagent `bellatrix-desktop-locator-specialist` — isolated resolver; returns up to 3 XPath candidates.
<!-- /bellatrix:domain -->

<!-- bellatrix:domain=web -->
## Web domain (`bellatrix web <verb>`)

Drives browsers over Selenium. Locator specialist: **`bellatrix-web-locator-specialist`**.
Narrow query: `bellatrix web find --session <s> --snapshot <path> --data-testid "…" --max 5 --json`
(also `--id`, `--role`, `--name`, `--text`, `--grep`, `--interactive-only`; at most `--max` lines, default 10).
`snapshot` saves a `.lines.txt` + `.records.json` pair and returns `{ path, lineCount, totalLines, approxTokens, truncated, summary }`;
a line reads `n12 button data-testid=login-submit type=submit {Sign in}` (`[S:host>host]` marks open shadow DOM; a ref is a
handle, not a locator). The main agent never reads those files (no Read, no `cat`, never `snapshot --inline`); only the locator specialist does.

Flow: `start-session --browser <chrome|firefox|edge>` → `navigate --url` →
`snapshot` → resolve a locator via the specialist (`candidates[0]`; it comes from `locator --ref` and is verified on the live page) → interact with `click`/`type-text`/`clear`/`select`/
`get-text`/`get-attribute`/`is-visible`/`is-enabled` (`--locator <s> [--strategy css|xpath|id|…]`;
XPath is auto-detected when it starts with `/`; legacy `--selector` also works; an element in open shadow DOM also needs `--shadow-path '<json array of host css>'`, with a CSS locator)
→ `close-session`. Locator ladder: `data-testid` → `#id` → `aria-label` → role+text
(xpath) → css → positional xpath. Web-only verbs: `navigate`/`back`/`forward`/`refresh`,
`select`, `wait-for-element`/`wait-for-page-ready`, `execute-js`. Every session re-attaches
across invocations: without `--remote-url` the CLI starts a detached local browser driver and
`close-session` stops it; with `--remote-url` the Selenium server is yours to run.
Also: `list-sessions`, `get-title`, `get-url`, `get-page-source` (guarded, never for the main agent), `take-screenshot`
(saves a PNG under `.bellatrix/screenshots/` → `{ path, width, height }`; `--out <file>` picks the file),
`locator --ref <nK>` (up to 3 locator candidates for a snapshot ref, each verified on the live page; the specialist runs it).
`execute-js` withholds a result over 1000 characters (`context_guard`); keep scripts to actions and short reads.
Every verb's flags and output: `bellatrix web help --json`.

### Skills & agents

- Skills `bellatrix-web-*` — components, locators & waits, page
  objects, test structure & lifecycle, validations & assertions, app services, recipes,
  project structure, code generation, execute-scenario, and the SPECTRA bridges
  (automate-spectra-test, execute-spectra-test).
- Agent `bellatrix-web-system-tests-generator` — end-to-end web test generation with
  SPECTRA TC-ID traceability.
- Subagent `bellatrix-web-locator-specialist` — isolated resolver; returns up to 3 verified selectors (`locator --ref`).
<!-- /bellatrix:domain -->

<!-- bellatrix:domain=mobile -->
## Mobile domain (`bellatrix mobile <verb>`)

Drives Android/iOS over Appium. Locator specialist: **`bellatrix-mobile-locator-specialist`**.
Narrow query: `bellatrix mobile find --session <s> --snapshot <path> --resource-id "…" --json`
(also `--content-desc`, `--class`, `--text`, `--grep`, `--interactive-only`).

Flow: `start-session --platform <android|ios> --app <path>` → `snapshot` → resolve a
locator via the specialist (`candidates[0]`; its `kind` is the `--strategy`) → interact with `click`/`type-text`/`clear`/`get-text`/`get-attribute`/
`is-visible`/`is-enabled` (`--locator <v> [--strategy <t>]`; default `accessibilityid`, or `xpath`
when the value starts with `/`; legacy `--locator-type`/`--locator-value` also work) → `close-session`.
Locator strategies: `accessibilityid` (most stable) → `id` → `androiduiautomator` /
`iospredicate` / `iosclasschain` → `classname`. Mobile-only verbs: `swipe`,
`scroll-to-element`, `background-app`, `launch-app`/`close-app`/`install-app`/
`remove-app`/`is-app-installed`, `get-context`/`set-context`/`get-contexts`, `get-orientation`/`set-orientation`.
Also: `list-sessions`, `get-page-source` (guarded, never for the main agent), `take-screenshot` (saves a PNG under
`.bellatrix/screenshots/` → `{ path, width, height }`; `--out <file>` picks the file); `tap` = `click`.
Every verb's flags and output: `bellatrix mobile help --json`.

### Skills & agents

- Skills `bellatrix-mobile-*` — components, locators & waits,
  page objects, test structure & lifecycle, validations & assertions, app services,
  recipes, project structure, code generation, execute-scenario, and the SPECTRA
  bridges (automate-spectra-test, execute-spectra-test).
- Agent `bellatrix-mobile-system-tests-generator` — end-to-end Android/iOS test generation
  with SPECTRA TC-ID traceability.
- Subagent `bellatrix-mobile-locator-specialist` — isolated resolver; returns up to 3 locator candidates.
<!-- /bellatrix:domain -->

<!-- bellatrix:domain=api -->
## API domain (API tests as code)

There is no `bellatrix api <verb>` command: API tests are code written with the BELLATRIX API module of your
language (C#: `Bellatrix.API`; Java: `bellatrix.api`). The project is `domains.api.project` in
`.bellatrix/config.json`. No snapshot, no locator specialist.

Run rules (api tests): one test process at a time (before `dotnet test`, `mvn` or `gradle` check that no other test
run is active, wait and check again, never kill a process you did not start). The API under test may need a local
runtime and a free port: check the port first and start the API only the way the project does. Default: build, then
hand off; run one targeted test only when the user asks.

### Skills & agents

- Skills `bellatrix-api-*` — project structure, client & config, requests, assertions, BDD logging, test lifecycle,
  data-driven tests, recipes, and code generation (including the SPECTRA TC-ID loop: read the test case, write the test
  with its TC-ID marker, update `automated_by`).
- Agent `bellatrix-api-system-tests-generator` — end-to-end API test generation with SPECTRA TC-ID traceability.
<!-- /bellatrix:domain -->