# Testing `bellatrix` (current release: 3.3.0)

> This guide always describes the latest release. Release history: [CHANGELOG.md](../CHANGELOG.md).

This guide walks you through the model-free `bellatrix` CLI on all three domains: desktop, web and mobile. Every
step uses PowerShell on Windows.

The CLI runs no AI model and starts no driver. **You start the driver, browser server or emulator yourself**, and
`bellatrix` attaches to it. Every command prints a single line of JSON. Errors look like this:

```json
{"error":{"code":"…","message":"…"}}
```

The codes you will meet most often:

| Code | Meaning |
|---|---|
| `usage` | A missing or invalid flag. |
| `session_not_found` | No session of that name (never started, closed, or pruned). |
| `driver_unreachable` | Nothing answered: the driver, Selenium server or browser is not running (or the connection broke or timed out, or the local driver could not be started). Start it yourself. A failure the driver *did* answer has its own code below, never this one. |
| `element_not_found` | Web, desktop and mobile: the element the verb should act on does not exist (`click`, `type-text`, `clear`, `get-text`, `get-attribute`, `is-visible`, `is-enabled`, and in web `select`, in mobile `scroll-to-element`). `is-visible` / `is-enabled` answer `false` only for an element that exists and the driver reports as not displayed, or as disabled. In desktop a collapsed control is not in the UI Automation tree, so for it `is-visible` is `element_not_found`. |
| `element_not_interactable` | Web, desktop and mobile: the element exists but the driver cannot act on it now (hidden, covered by another element, disabled, off screen). Wait for it (desktop: `wait-visible` / `wait-enabled`), scroll to it or close what covers it, then repeat. The desktop `double-click`, `right-click`, `check`, `uncheck` and `select` also answer it for a disabled element, for a control with no toggle state and for a choice the control did not take. |
| `stale_element` | The driver dropped its reference to the element (the page, window or screen changed since it was found). Find the element again and repeat; waiting or scrolling does not help. |
| `invalid_selector` | The locator is malformed for its strategy (a bad XPath or CSS selector). Fix the locator; repeating does not help. |
| `no_such_window` | The window or browser tab the session was on is closed. Web: start a new session. Desktop: `attach-window` or `reattach-session` to a window that is open. |
| `javascript_error` | A script the driver ran in the page threw. The message carries the driver's text. |
| `wait_timeout` | The driver reported a timeout (a page load or script ran out of time; the message says which), or a desktop `wait-visible` / `wait-enabled` / `wait-gone` did not see its condition within `--timeout-ms`: `error.details` is `{condition, timeoutMs}`. |
| `driver_error` | The driver answered with an error none of the codes above covers (the message is the driver's own text), for example an unexpected alert, or a call the driver does not support. |
| `ambiguous_window` | Desktop `attach-window` / `reattach-session`: several windows contain the title and none equals it, or several windows have exactly that title. `error.details.candidates` lists their full titles; repeat with a unique one. An exact title that is unique always wins over a longer title that contains it. |
| `reattach_timeout` | Desktop `reattach-session`: the window was not found, or the driver did not answer, within the time budget (30 s; `McpSettings__ReattachTimeoutSeconds` changes it). `error.details` has `windowTitle` and `budgetSeconds`. The session is untouched and keeps answering; check the driver and the title, then repeat. |
| `snapshot_not_found`, `ref_not_found`, `snapshot_stale` | A snapshot or a ref the `locator` verb needs is missing or out of date ([snapshot-lines-v1.md](snapshot-lines-v1.md)). |
| `context_guard` | Whole-page output without `--allow-large` (humans only). |
| `error` | Any other failure; the message says which. |

## 1. Install

You need the .NET 10 SDK. Install the current release from NuGet.org (to install from the GitHub release `.nupkg`
instead, see [INSTALL-PREVIEW.md](INSTALL-PREVIEW.md)):

```powershell
# First install:
dotnet tool install -g Bellatrix.Cli
# …or, if an older bellatrix is already installed:
dotnet tool update  -g Bellatrix.Cli

bellatrix --version          # → {"version":"3.3.0"}
```

To try a build from source, pack it and add the folder as a source:

```powershell
git clone https://github.com/AutomateThePlanet/BELLATRIX-Agent
cd BELLATRIX-Agent
dotnet pack src\Bellatrix.Cli\Bellatrix.Cli.csproj -c Release -o .\artifacts\nuget
dotnet tool update -g Bellatrix.Cli --add-source .\artifacts\nuget --version 3.3.0
```

> **Run every command for one test from the same folder.** Sessions are stored in `.\.bellatrix\sessions.db` and
> snapshots in `.\.bellatrix\snapshots\`, both relative to the current directory. Each command is a separate
> process that re-attaches to the session by name (`--session`); there is no daemon.

Optional: to scaffold the AI skills and subagents for your AI agent, run this in an empty folder (or your test repo):

```powershell
bellatrix init --agent claude --domains desktop,web,mobile,api --json  # or copilot, cursor, devin, codex, gemini, antigravity, kiro, opencode
bellatrix init --agent claude,cursor --dry-run --json                  # several agents; preview only
```

Each agent gets its own native layout (see the provider matrix in the [README](../README.md)). For Claude this writes
`.claude/skills/bellatrix-*`, `.claude/agents/bellatrix-*` and `.bellatrix/bellatrix.instructions.md`, plus one
`@import` line in `CLAUDE.md`. It registers **no** MCP server. Without `--agent`, `init` re-uses the agents already
scaffolded, or detects the single agent present (`.claude/`, `.cursor/`, `.github/agents/`, `.devin/`, `.codex/`,
`.gemini/` …), and otherwise exits 2 and asks.

**Language.** The skills' code examples come in three BELLATRIX flavors:

```powershell
bellatrix init --agent claude --language java --domains desktop,web,mobile --json
bellatrix init --agent claude --language typescript --domains web --json
```

**API domain.** `api` (API tests as code with the BELLATRIX API module: C# `Bellatrix.API`, Java `bellatrix.api`) is part of
the default `--domains`, which is all four. It has no `bellatrix api` command and no live session: `init` writes 9 skills
and one generator subagent, and the agent writes the tests and builds them. For TypeScript, which has no API module, the
default skips `api` and prints one line saying so; `--domains api --language typescript` exits 2 and writes nothing.

Without `--language`, `init` uses the language recorded in `.bellatrix/manifest.<agent>.json`, else detects it from the
repo root (`*.csproj`/`*.sln` → csharp, `pom.xml`/`build.gradle*` → java, `package.json` + `tsconfig.json` →
typescript), else falls back to csharp with a notice. Several detected → exit 2. **TypeScript is web only:** for
`--domains desktop|mobile` it scaffolds just `execute-scenario`, `execute-spectra-test` and the locator specialist and
prints a warning. To set up the Maven or npm project the generated code builds in, see
https://bellatrix.solutions/agent/languages/.

---

## 2. Desktop — Windows Calculator

**Prerequisites**

- Windows 10/11.
- **WinAppDriver** listening on `http://127.0.0.1:4723`. It needs Developer Mode on; start `WinAppDriver.exe`
  yourself.
- *Alternative:* Appium with the NovaWindows driver on the same URL. Set
  `$env:McpSettings__DriverType = "NovaWindows"`.
- Optional: `$env:McpSettings__ServerUrl` to use a different driver URL.

**Flow.** Set the environment variables in the **same** PowerShell window, then run the commands one by one.

```powershell
$env:McpSettings__Apps__0__Name = "calculator"
$env:McpSettings__Apps__0__Path = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"

bellatrix desktop list-apps --json
bellatrix desktop start-session --app calculator --session calc --json
bellatrix desktop snapshot --session calc --json
#   → {"path":".bellatrix\\snapshots\\…lines.txt","lineCount":…,"totalLines":…,"approxTokens":…,"truncated":false,"summary":…}
bellatrix desktop find --session calc --snapshot <path-from-above> --automation-id num7Button --max 5 --json
#   → {"lines":["n21 Button AutomationId=num7Button Name=Seven"],"count":1,"total":1,"truncated":false,…}
bellatrix desktop locator --session calc --ref n21 --snapshot <path-from-above> --json
#   → up to 3 verified XPath candidates, e.g. "//*[@AutomationId='num7Button']"
bellatrix desktop click --session calc --locator "//*[@AutomationId='num7Button']" --json
bellatrix desktop get-text --session calc --locator "//*[@AutomationId='CalculatorResults']" --json
#   → e.g. {"text":"Display is 7"}
bellatrix desktop get-attribute --session calc --locator "//*[@AutomationId='num7Button']" --attribute Name --json
bellatrix desktop close-session --session calc --json
```

`close-session` on a session attached to a window (`attach-window`, `reattach-session`) closes that window: ending the driver session closes the window it was attached to (measured with WinAppDriver 1.2). There is no separate `close-window` verb: on WinAppDriver 1.2 `close-session` already closes the window the session is on (a dialog attached with `attach-window`, or the main window of the launched app, which ends the app), so a second verb would do the same. A `reattach-session` to the window the session is already attached to changes nothing (`"reattached": false`): no session is ended or created, so the window stays open. A `reattach-session` that fails (the window is not found, `ambiguous_window`, or `reattach_timeout`) changes nothing: the window is found and checked before the current driver is replaced, so the session stays on its window and keeps answering.

You can also start an app without configuring it first: `start-session --app-path <exe or AUMID>`.

**Pointer, toggle, selection and wait verbs (3.4.0).** `double-click` and `right-click` (for live execution only: the BELLATRIX desktop components have no `DoubleClick` or `RightClick`,
so generated test code does not call them), `check` and `uncheck` (idempotent: nothing is clicked when the box is already in the wanted state; a control with no toggle state is refused),
`select --text <item>` (a combo box is expanded first; the item is found by its exact `Name`, under the control, then on the window, and checked afterwards; an item of a list that is scrolled out of
view is not in the UI tree and is `element_not_found`), `wait-visible`, `wait-enabled`, `wait-gone` (the condition is checked every 250 ms; `--timeout-ms`, default 10000; a timeout is exit 1 `wait_timeout`
with `error.details` `{condition, timeoutMs}`) and `take-screenshot --locator <xpath>` (one element). A disabled element is `element_not_interactable` for the pointer and toggle verbs.

What WinAppDriver 1.2 does, measured in the Desktop E2E job (a probe of the raw wire forms, run on a `windows-latest` runner on 2026-12-21; the verbs are built on these answers):

- Its W3C `/actions` refuse a mouse ("Currently only pen and touch pointer input source types are supported") and `/execute` is "Command not implemented", so the double click is `POST /moveto` then `POST /doubleclick`, and the right click `POST /moveto` then `POST /click {"button": 2}` (JSON Wire).
- A click on a disabled element is answered with success and does nothing; the new verbs check `Enabled` first. The existing `click` is unchanged.
- A collapsed control is not in the UI Automation tree: `/elements` answers an empty list (about 0.6 s), so `wait-visible` keeps polling instead of failing. The id of an element that has since gone still answers `displayed` false and its old `text`; a click on it is "element not interactable". WinAppDriver does not answer `stale element reference`.
- The items of a combo box are in the tree only while it is expanded. A check box reports `Toggle.ToggleState` as `0` (off) or `1` (on). `GET /element/{id}/screenshot` returns the element's own PNG.
- `close-session` on a session attached to a popup closed the popup (the app reported it); a launched app exited. `GET /window_handles` keeps listing the handle of a window that was closed this way, so a window list is not proof that a window is open.

NovaWindows: `double-click` and `right-click` run its `windows: click` script (`times: 2`, `button: "right"`) and `check`/`uncheck` read `windows: getToggleState`. These request bodies come from the driver's documentation and
are pinned by unit tests (`DesktopNewVerbsTests`); they have **not** been run against a live NovaWindows.

**CI.** The `Desktop E2E` workflow (`.github/workflows/desktop-e2e.yml`, by hand, nightly and on changes to its own files; not a
required check) runs the same verbs against the BELLATRIX WPF and WinForms demo apps on a `windows-latest` runner with WinAppDriver
(`tests/Bellatrix.Cli.E2E/DesktopLocatorE2ETests.cs`, `scripts/desktop-e2e-ci.ps1`). Calculator stays a local check.

---

## 3. Web — Chrome against the BELLATRIX demo shop

**Prerequisites**

- Google Chrome (or Edge / Firefox). **No Selenium server is needed.** Since 2.3.0, `start-session` without
  `--remote-url` starts the browser driver (chromedriver/msedgedriver/geckodriver) as a separate background
  process. Later commands re-attach to it, and `close-session` stops it. The reply says
  `"driverServer":"local"`.
- Optional: use your own Selenium server (Grid or standalone) with `--remote-url http://localhost:4444`. The reply
  then says `"driverServer":"remote"`, and that server is never stopped by `bellatrix`.

**Flow**

```powershell
bellatrix web start-session --browser chrome --session w1 --json
bellatrix web navigate --session w1 --url https://demos.bellatrix.solutions/ --json
bellatrix web snapshot --session w1 --json
#   → {"path":".bellatrix\\snapshots\\…lines.txt","lineCount":…,"totalLines":…,"approxTokens":…,"truncated":false,"summary":…}
bellatrix web find --session w1 --snapshot <path-from-above> --text "Falcon 9" --json
#   → {"lines":["n75 a href=… {Falcon 9 …}", …],"count":…,"total":…,"truncated":false,"query":…,"snapshot":"…"}
bellatrix web locator --session w1 --ref <n-from-a-line> --snapshot <path-from-above> --json
#   → {"ref":"n75","domain":"web","candidates":[{"kind":"css","value":"…","stability":"stable","signal":"…","checks":{…}}],"lacked":false,"rejected":0,"note":"…"}
bellatrix web get-page-source --session w1 --json
#   → {"error":{"code":"context_guard",…}}: whole-page output needs --allow-large (humans only)
bellatrix web click --session w1 --locator "[data-product_id*='28']" --json        # CSS
bellatrix web get-title --session w1 --json
bellatrix web get-text --session w1 --locator "//h2[contains(.,'Falcon 9')]" --json  # XPath, auto-detected
bellatrix web close-session --session w1 --json                                      # → "driverStopped":true
```

`--strategy` accepts `css`, `xpath`, `id`, `class`, `name`, `tag`, `linktext` and `partiallinktext`. When it is
omitted, a locator starting with `/` or `(/` is treated as XPath and anything else as CSS. The older `--selector`
flag still works.

---

## 4. Mobile — Android emulator

**Prerequisites**

- **Appium 3** server on `http://127.0.0.1:4723` with the `uiautomator2` driver installed:

  ```powershell
  appium driver install uiautomator2
  appium
  ```

- An Android emulator that is booted and visible in `adb devices`.
- An APK on disk. Example: Appium's `ApiDemos-debug.apk`.
- WinAppDriver also uses port 4723. Stop it first, or run Appium on another port and pass `--appium-url`.

**Flow**

```powershell
bellatrix mobile start-session --platform android --app C:\apks\ApiDemos-debug.apk --session m1 --json
bellatrix mobile snapshot --session m1 --json
bellatrix mobile find --session m1 --snapshot <path-from-above> --text "Views" --json
bellatrix mobile click --session m1 --locator "Views" --json                     # default strategy: accessibilityid
bellatrix mobile get-orientation --session m1 --json
bellatrix mobile close-session --session m1 --json
```

Supported values for `--strategy` (the older `--locator-type`/`--locator-value` flags still work). Without
`--strategy`, a value starting with `/` is XPath and anything else is `accessibilityid`:

- On every platform: `accessibilityid`, `id`, `xpath`, `classname`.
- Android only: `androiduiautomator`.
- iOS only: `iospredicate`, `iosclasschain`.

For iOS use `--platform ios --app <.app | bundleId>`; this needs macOS and XCUITest.

---

## 5. Session housekeeping (any domain)

```powershell
bellatrix sessions --json            # every stored session, with its domain
bellatrix sessions --prune --json    # drop rows idle longer than the keep-alive
bellatrix web list-sessions --json   # only web sessions (desktop/mobile likewise)
```

Since 2.1.0, sessions are stored per domain. The same `--session` name can be used in web and desktop at the same
time, and pruning one domain never removes another domain's sessions.

### Reference and tracing

```powershell
bellatrix help                       # every command, flag, default and output shape
bellatrix web help --json            # one domain, machine-readable
$env:BELLATRIX_TRACE = "$PWD\trace.jsonl"   # one JSON line per invocation (--text values redacted)
bellatrix web list-sessions --json; Get-Content .\trace.jsonl; Remove-Item Env:\BELLATRIX_TRACE
```

### Scaffolding a real project (no driver needed)

```powershell
bellatrix init --agent claude --dry-run --json      # plan[]: every path, its action and the reason; nothing is written
bellatrix init --adopt --agent claude --json        # existing BELLATRIX test project: detected, your code untouched
bellatrix add-domain api --dry-run --json           # what adding one domain would do
bellatrix verify --json                             # read-only consistency check; exit 1 lists the problems
bellatrix verify --strict --json                    # warnings fail too
```

Exit code 3 from `init` means files that no manifest records were skipped (`conflicts` lists them). `--regenerate`
overwrites them and lists every overwritten path in `overwritten`.

A repository scaffolded by an older `init` that wrote no manifest (`ai-in-qa-agents-demo` and other pre-manifest scaffolds) has
files that no manifest records, so a plain `init` exits 3 there. Run `bellatrix init --dry-run` to see what would be overwritten,
then `bellatrix init --regenerate` once; from then on the manifests record every file and a plain `init` is enough.

---

## 6. Known limits

| Limit | Workaround |
|---|---|
| Desktop (WinAppDriver) and mobile (Appium) both default to port 4723. | Run one at a time, or move one of them with `McpSettings__ServerUrl` or `--appium-url`. |
| The Copilot **cloud** agent and Devin may not read `.claude/agents`; with Claude + Codex/Gemini/Antigravity, Copilot, Cursor and OpenCode may list each skill twice. Antigravity's file-creating tool name is undocumented (its generator lists only documented tools); Kiro agents need Kiro CLI 3.x (Markdown agents). Gemini CLI works only with Gemini Code Assist licences or API keys. | See [Known limits](../README.md#known-limits) in the README for each agent. |
| **TypeScript has no desktop/mobile skills** (BELLATRIX-JavaScript has no component/page layer there) — use C# or Java. The skills document several BELLATRIX framework bugs found in the source (C# mobile `GetText()` recursion, Java desktop `byXPath`, Java lifecycle `equals()`), with workarounds. | Use C# or Java for desktop and mobile. For a framework bug, follow the workaround in the skill. |
| `init` **removes** `bellatrix-desktop-mcp`, `bellatrix-web-mcp` and `bellatrix-mobile-mcp` entries from `.mcp.json`, `.vscode/mcp.json`, `.claude/settings.json` and the selected agents' own MCP files (`.cursor/mcp.json`, `.devin/mcp_config.json`, `.codex/config.toml`, `.gemini/settings.json`, `.github/mcp.json`, `.agents/mcp_config.json`, `.kiro/settings/mcp.json`, `opencode.json(c)`). Other servers' entries are kept. | Don't run `init` in a repo that still depends on a BELLATRIX MCP server until it has moved to the CLI. |
| The first 2.1.0+ command converts an existing `.bellatrix/sessions.db` to the per-domain format. Older `bellatrix` versions can no longer write sessions to it. | Upgrade everyone to ≥ 2.1.0, or delete `.bellatrix/sessions.db`. |
| A 2.2 re-run renames `.bellatrix/manifest.json` to `manifest.claude.json`. Older `bellatrix` versions will then treat every scaffolded file as unmanaged. | Upgrade everyone to ≥ 2.2.0. |

**Found a problem?** Open an issue at https://github.com/AutomateThePlanet/BELLATRIX-Agent/issues with the commands
you ran, the JSON each one printed (`bellatrix --version` included), and anything that differed from this guide.
