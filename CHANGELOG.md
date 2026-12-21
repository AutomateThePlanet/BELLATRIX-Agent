# Changelog

All notable changes to `Bellatrix.Cli` (the `bellatrix` command) are documented here. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Versions before 3.1.2 were distributed as packages outside NuGet.org; 3.1.2 is the first version from this
repository. 3.1.4 was published on
[GitHub Releases](https://github.com/AutomateThePlanet/BELLATRIX-Agent/releases) only; 3.2.0 is the first version on NuGet.org
(`dotnet tool install -g Bellatrix.Cli`). Every release also attaches its `.nupkg` to the GitHub release, for
installs with `--add-source` ([docs/INSTALL-PREVIEW.md](docs/INSTALL-PREVIEW.md)).

## [Unreleased]

### Added
- Desktop verbs `double-click`, `right-click`, `check`, `uncheck`, `select --text <item>` (combo box or list box), `wait-visible`, `wait-enabled`, `wait-gone`
  (`--timeout-ms`, default 10000; a timeout is exit 1 `wait_timeout` with `details` `{condition, timeoutMs}`), and `take-screenshot --locator <xpath>` for one element.
  WinAppDriver 1.2 refuses W3C mouse actions and `windows:` scripts, so the pointer verbs use its JSON Wire `moveto`/`doubleclick`/`click`
  (measured in the Desktop E2E job); on NovaWindows they run the `windows: click` and `windows: getToggleState` scripts from its documentation, which are
  pinned by unit tests and not verified against a live driver. `double-click` and `right-click` are for live execution: the BELLATRIX desktop components
  have no such methods, so generated test code never calls them. There is no `close-window` verb: on WinAppDriver 1.2 `close-session` already closes the window the
  session is on. `docs/TESTING.md` has the measurements.
- `scripts/export-website-data.ps1` also writes the website's `agent-changelog.json` from this file (`scripts/changelog-json.ps1`). A version section
  that has `<!-- website:summary: … -->`, `<!-- website:skip -->` or `<!-- website:text: … -->` comments is generated from its bullets (summary, entries
  left out, entries worded for the website); older versions stay as they are in the website file. The comments are invisible on GitHub. The 3.3.0
  section carries them. <!-- website:skip -->

### Changed
- The web, desktop and mobile execute-scenario, execute-spectra-test and automate-spectra-test skills, and the web and desktop locator specialists, say what to do for each error code:
  `element_not_found` (not shown, or re-delegate), `stale_element` (find it again, retry once), `element_not_interactable` (wait or scroll, retry once),
  `invalid_selector` (re-delegate with `rejected`), `no_such_window` (list or attach windows), `javascript_error` / `driver_error` (report the driver's message, do not guess)
  and `wait_timeout` (report the condition and timeout). The mobile text only tells the agent how to read the reply; it adds no locator or snapshot logic.
- README and `docs/TESTING.md` name Appium 3 for mobile (the Android E2E job runs Appium 3.9.1), not Appium 2.
- Web, desktop and mobile: a failure the driver answered keeps its own error code. New codes `element_not_interactable`, `stale_element`,
  `invalid_selector`, `no_such_window`, `javascript_error`, `wait_timeout` and `driver_error` (any other answer of the driver; its message is
  passed through). `driver_unreachable` is now only for a failure to connect: nothing answered, the connection broke or timed out, or the local driver
  could not be started. WinAppDriver 1.2 answers a malformed XPath with the JSON Wire error `XPath Lookup Error`; that is now `invalid_selector`
  too (Selenium 4 does not know the name). A script that waited on `driver_unreachable` for a not-clickable element must read the new codes. The error table in
  `docs/TESTING.md` lists them.

### Fixed
- Web and mobile reported every failure of the driver (a hidden element, a stale element, a malformed locator, a closed window, a script error) as
  `driver_unreachable` ("start your driver"), and desktop reported them as the generic `error`. One classifier now serves the three domains.
- Mobile labelled every failure while finding an element, other than "no such element", "Element not found with ..." with the generic code `error`
  (a malformed locator, a stale element, a lost connection). They now keep their own code and the driver's message, with the locator appended;
  `element_not_found` is only for an element that is not there. An unsupported locator type is `bad_request`.
- `init --dry-run` and `add-domain --dry-run` printed `.bellatrix/config.json: created` on stderr although a dry run writes nothing. It now says
  `would create` (or `would merge` / `would replace`). The `config.status` value in the JSON is unchanged.
- Desktop `reattach-session` to the window the session is already attached to ended that session and created a new one, which closes the window on
  WinAppDriver. It now changes nothing (no session is ended or created, the window stays open) and the reply says `"reattached": false`; when the
  session moved to another window the reply has `"reattached": true`.

## [3.3.0] - 2026-12-20

<!-- website:summary: Needs the .NET 10 SDK. Web and desktop snapshots are now compact lines, a new `locator` verb returns checked locator candidates, and `init` gained `-&#45;adopt`, `add-domain` and `verify`. See [Locators](/agent/locators/) and [Scaffolding and health checks](/agent/scaffolding/). -->

### Added
- The `api` domain: skills and a generator subagent for API tests as code with the BELLATRIX API modules, in C# (`Bellatrix.API`)
  and Java (`bellatrix.api`). Nine skills (`bellatrix-api-project-structure`, `-client-and-config`, `-requests`, `-assertions`,
  `-bdd-logging`, `-test-lifecycle`, `-data-driven-tests`, `-recipes`, `-generate-code`) and `bellatrix-api-system-tests-generator`.
  `generate-code` and the generator carry the full SPECTRA loop (read the test case, write the test with its `ManualTestCase`
  marker, update `automated_by`). There is no `bellatrix api` command, snapshot or locator specialist. `domains.api` is a valid
  `.bellatrix/config.json` domain, and `init` finds a project that references `Bellatrix.API` / `bellatrix.api`.
  TypeScript has no API module, so `--domains api --language typescript` exits 2 and writes nothing. <!-- website:text: The `api` domain for C# and Java: nine skills and a test generator for API tests with the BELLATRIX API modules. TypeScript has no API module. See [API tests](/agent/api/). -->
- Template API check (AGENTS.md rule 6): `scripts/template-api-check.ps1` and the `template-api-check` workflow check every
  framework API name the language templates use (imports, component types, attributes, base types, enum members, app
  members, the `Create*`/`Validate*`/`To*`/`Wait*` families) against the BELLATRIX, BELLATRIX-Java and BELLATRIX-JavaScript sources at the
  refs pinned in `framework-pins.json`, read only, and write a JSON and markdown report; deliberate exceptions go to
  `framework-api-exceptions.json` with a reason. The release workflow repeats the check against framework release tags (`-RequireTags`: C# and Java must be tags; a pin marked
  `"preview": true` in `framework-pins.json`, today TypeScript, may be a commit, and the log says so).
  The checker is a repository tool (`tools/Bellatrix.TemplateApiCheck`), not part of the `Bellatrix.Cli` package. <!-- website:skip -->
- API compile smoke: `scripts/api-compile-smoke.ps1` and the `api-compile-smoke` workflow (also run by `release.yml` before
  packing) clone BELLATRIX (C#) and BELLATRIX-Java at the refs pinned in `framework-pins.json`, run `bellatrix init --domains api`
  in a minimal test project, write the code examples of the emitted api skills into it and build it with the command `init`
  recorded (`dotnet build` / `mvn test-compile`). No test is run and no API is called. A method example gets only the
  imports its own skill file shows. It found and fixed missing imports in the C# `bdd-logging`, `data-driven-tests`,
  `generate-code`, `recipes` and `test-lifecycle` examples and generator agent, and in the Java `client-and-config`,
  `data-driven-tests` and `generate-code` examples and generator agent (including the `ManualTestCase` import). <!-- website:skip -->
- The "lines v1" snapshot format: [docs/snapshot-lines-v1.md](docs/snapshot-lines-v1.md), an in-page collector, a
  plain-C# formatter and the generated-token rules (`VolatilityRules`), with fixture pages and golden files. <!-- website:text: Snapshot format "lines v1" for web and desktop: one line per element with a few stable signals (for example `n21 Button AutomationId=num7Button Name=Seven`), no generated ids or class names, no state. `snapshot -&#45;max-lines <n> -&#45;keep <n>` and `find -&#45;max <n> -&#45;keep <n>` limit the output; `-&#45;include-brittle` also lists elements that only have a generated class. -->
- `bellatrix web snapshot --max-lines <n> --keep <n>` and `bellatrix web find --max <n> --keep <n>`. <!-- website:skip -->
- `bellatrix web locator --ref <nK> [--snapshot <path>] [--allow-brittle]`: up to 3 ranked locator candidates for one snapshot line,
  each checked live (unique, on target, non-volatile, non-positional, no state); `lacked: true` instead of a guess. Error
  codes `snapshot_stale`, `snapshot_not_found`, `ref_not_found`, `session_not_found`, `usage`. <!-- website:text: `bellatrix web locator -&#45;ref <nK>` and `bellatrix desktop locator -&#45;ref <nK>`: up to three ranked locator candidates for one snapshot line, each checked on the live page or window; `lacked: true` instead of a guess. See [Locators](/agent/locators/). -->
- `--shadow-path '<json array of host css>'` on the web element verbs (`click`, `type-text`, `clear`, `select`, `get-text`,
  `get-attribute`, `is-visible`, `is-enabled`, `wait-for-element`) reaches elements in open shadow roots; `locator` returns the path. <!-- website:text: `-&#45;shadow-path '<json array of host css>'` on the web element verbs reaches elements in open shadow roots. -->
- `bellatrix web snapshot --include-brittle` and `web find --include-brittle`: brittle-only interactive elements get a `~class=` line and a ref. <!-- website:skip -->
- `.records.json` also stores `url`, `includeBrittle` and `hostIds`. <!-- website:skip -->
- Context guard: `snapshot --inline`, `get-page-source` and `take-screenshot --inline` (web, desktop, mobile) fail with
  `{"error":{"code":"context_guard",…}}` unless `--allow-large` is passed (humans only; the templates tell the main agent never
  to pass it). Web `execute-js` always runs, but a result over 1000 characters is withheld the same way. <!-- website:text: Context guard: `snapshot -&#45;inline`, `get-page-source` and `take-screenshot -&#45;inline` fail with `context_guard` unless a human passes `-&#45;allow-large`. The templates tell the main agent never to pass it. -->
- One locator-specialist return schema for web, desktop and mobile: `{ref?, domain, candidates[{kind, value, shadowPath?,
  stability, signal}], lacked, note?}`, at most 3 candidates. The web specialist builds it from `web locator --ref`. <!-- website:text: One locator-specialist reply for web, desktop and mobile: `{ref?, domain, candidates[], lacked, note?}`, at most three candidates. -->
- The Claude locator-specialist subagent declares `tools: Read, Grep, Glob, Bash` (the other agents already restricted it). <!-- website:skip -->
- CI job `browser-tests`: headless Chrome runs the lines-format browser tests, including the built `bellatrix` CLI
  (`snapshot` / `find`) against local fixture pages. <!-- website:skip -->
- `init --dry-run` prints a `plan` of every path with its action (`create`, `update`, `unchanged`, `record`, `skip-edited`,
  `skip-unrecorded`, `overwrite`, `remove`, `keep-edited`) and the reason, also for the host-file line and MCP cleanup, and writes
  nothing. A real run reports the same `plan`. <!-- website:text: `bellatrix init -&#45;dry-run` lists every path with its action and the reason (`plan`); a real run reports the same plan. -->
- `init --adopt` initializes a repository that already has a BELLATRIX test project without touching its code: it detects the
  language, the domains that have a project (or those named by `--domains`) and the test framework (NUnit or MSTest, JUnit 5 or
  TestNG, playwright or vitest), reports them in `adopt`, and refuses with exit code 2 and nothing written when it cannot. <!-- website:text: `bellatrix init -&#45;adopt` sets up a repository that already has a BELLATRIX test project, without touching its code. -->
- `bellatrix add-domain <domain>` adds one domain (desktop, web, mobile or api) to an initialized project for every agent in
  its manifests (`--agent` limits it; `--dry-run` previews). It refuses before writing anything when its own files collide
  (exit code 3) and, like `init`, exits 2 for TypeScript + api. <!-- website:text: `bellatrix add-domain <domain>` adds one domain to an initialized project; `bellatrix verify` checks the scaffolding offline and read-only. See [Scaffolding and health checks](/agent/scaffolding/). -->
- `bellatrix verify` checks that an initialized project is consistent, offline and read-only: missing, modified and outdated files,
  hand-written `bellatrix-*` entries, domains configured but not installed, manifests that disagree per agent, the config, and the
  BELLATRIX framework version against the pin the templates were written for (reported as `differs` or `unknown`). A tag pin
  (annotated or lightweight, loose or packed) is resolved to its commit with `git rev-parse <pin>^{commit}` in the framework
  checkout (local and read-only); without `git` on the PATH, or when the checkout has no such tag, the answer is `unknown`.
  Exit code 1 for problems; warnings exit 0, or 1 with `--strict`. <!-- website:skip -->
- The `bellatrix-project-scaffolding` skill (every agent, language and domain selection) tells the AI agent to use `init`,
  `init --adopt`, `add-domain` and `verify` and never to write or edit `bellatrix-*` files by hand; the instruction fragment points at it. <!-- website:text: The `bellatrix-project-scaffolding` skill tells your agent to use these commands and never to write `bellatrix-*` files by hand. -->
- Manifests (format 2.6) record `domains`, the `cli` version and `framework` (`detected` and the `templatePin` from the embedded
  `framework-pins.json`), and are written sorted. Older manifests still load. <!-- website:skip -->
- Exit code 3 (conflict) in the exit-code table. <!-- website:text: Exit code 3 (conflict) and the error codes `element_not_found`, `ambiguous_window`, `reattach_timeout`, `snapshot_stale`, `snapshot_not_found`, `ref_not_found` and `context_guard`. See [Error codes](/agent/error-codes/). -->
- Desktop gets the lines v1 snapshot ([docs/snapshot-lines-v1.md](docs/snapshot-lines-v1.md), "Desktop (UIA)"): the driver's page source
  becomes one line per element (`n21 Button AutomationId=num7Button Name=Seven`), generated AutomationIds and ClassNames (GUID, long
  numbers, WinForms hashes, `HwndWrapper` instances) are never printed, and state and `RuntimeId` stay out of the lines.
  `bellatrix desktop snapshot --max-lines <n> --keep <n> --include-brittle` and `bellatrix desktop find --max <n> --keep <n>`
  (also `--text`, `--automation-id`, `--control-type`). <!-- website:skip -->
- `bellatrix desktop locator --ref <nK> [--snapshot <path>] [--allow-brittle]`: up to 3 ranked XPath candidates for one snapshot line
  (`//*[@AutomationId=…]`, then Name or ClassName with the ControlType, then an XPath scoped under a stable ancestor), each checked on the
  live window (unique, the same element by `RuntimeId`, non-volatile, non-positional, no state); `lacked: true` instead of a guess. Same reply
  and error codes as `web locator`. <!-- website:skip -->
- CI job `Android E2E` (`.github/workflows/android-e2e.yml`): Appium 3 with the uiautomator2 driver, an emulator and the public ApiDemos app on
  `ubuntu-latest`, driving the built `bellatrix` CLI through the mobile E2E tests (`start-session`, `snapshot`, `find`, `click`, `get-text`,
  `close-session`); by hand, nightly and on changes to its own files; not a required check. <!-- website:skip -->
- CI job `Desktop E2E` (`.github/workflows/desktop-e2e.yml`): WinAppDriver and the BELLATRIX WPF and WinForms demo apps on
  `windows-latest`, by hand, nightly and on changes to its own files; not a required check. <!-- website:skip -->

### Changed
- `init` no longer overwrites files it did not write: a file at a scaffold path that no manifest records is skipped and listed in
  `conflicts` and `init` exits 3, unless it is identical to the template (then it is recorded) or you pass `--regenerate` (every
  overwritten path is listed in `overwritten`). A repository scaffolded by an older `init` that wrote no manifest (for example
  `ai-in-qa-agents-demo`) therefore needs one `init --regenerate`; `bellatrix verify` and `init --dry-run` show beforehand what
  it would overwrite. <!-- website:text: `init` no longer overwrites files it did not write: such a file is skipped, listed in `conflicts`, and `init` exits 3. `-&#45;regenerate` overwrites it and lists every overwritten path. -->
- `init --domains <unknown>` is a usage error (exit code 2, nothing written), like `add-domain`; it used to exit 1. <!-- website:text: `init -&#45;domains <unknown>` is a usage error (exit code 2); it used to exit 1. -->
- `init --domains <fewer>` after a wider run keeps the other domains' sections in the shared instruction fragment (it used to
  drop them while their skills stayed). <!-- website:skip -->
- `init` now includes the api domain by default (C# and Java): `--domains` defaults to `desktop,web,mobile,api`. For TypeScript the
  default skips api and says so in one line. <!-- website:text: `init` includes the api domain by default for C# and Java (`-&#45;domains desktop,web,mobile,api`). For TypeScript the default skips api; asking for it explicitly exits 2. -->
- The template API check knows the api domain (`Bellatrix.Api` / `bellatrix.api` sources) and checks the `Assert*` response
  extensions there only (`domainFamilies` in `rules.json`). <!-- website:skip -->
- The locator-specialist subagents return the new schema instead of `{strategy, selector}` (web), a bare XPath (desktop) or
  `{locatorType, locatorValue}` (mobile). The templates tell the main agent to use `candidates[0]`, to re-delegate with
  `rejected: [<failed value>]` after a live miss instead of trying "alternative" selectors, to ask for a hint when
  `lacked: true`, and to pass `--shadow-path` for a candidate with a `shadowPath`. The language templates show the
  CSS-only shadow-root chain per language. <!-- website:text: The locator specialists return the new reply with candidates; the templates tell the agent to use the first candidate, to ask again with the failed value after a live miss and to ask you for a hint when a locator is lacked. -->
- Web `find` names its query mode like the flag (`text`, `data-testid`, `id`, `role`, `name`, `grep`, `interactive-only`)
  instead of the enum name. `web locator` leaves out an empty `note`. <!-- website:skip -->
- Lines v1: a shadow host with a non-generated id prints as `tag#id` in `[S:...]` (`[S:div#basicShadowHost]`); hosts without one are unchanged. <!-- website:skip -->
- Desktop `attach-window` and `reattach-session` match the window title exactly first and only then by "contains". Before, the first
  window containing the title won, so `Foo` could attach `Foo Settings`. If several windows contain the title and none equals it,
  the verb fails at once with the new error code `ambiguous_window` (the full titles are in `error.details.candidates`) instead of
  attaching one of them by chance. The new-session requests are unchanged; the window lookup sends one more `elements` request (the exact
  match) before the "contains" one. <!-- website:text: Desktop `attach-window` and `reattach-session` match the exact window title first and fall back to "contains". If several windows match, the verb fails with `ambiguous_window` and lists the titles instead of picking one. -->
- A missing element is the error code `element_not_found` in the element verbs of all three domains (`click`, `type-text`, `clear`,
  `get-text`, `get-attribute`, `is-visible`, `is-enabled`, in web `select`, in mobile `scroll-to-element`). It was the generic `error`.
  The error table is in [docs/TESTING.md](docs/TESTING.md); the desktop, web and mobile `execute-scenario` skills describe it. <!-- website:text: A missing element is `element_not_found` in the element verbs of all three domains; `is-visible` and `is-enabled` answer `false` only for an element that exists. -->
- Desktop `attach-window` / `reattach-session` also fail with `ambiguous_window` when several windows have exactly the requested title
  (the first one used to win silently); `error.details.candidates` lists them. <!-- website:skip -->

### Changed (breaking)
- Web `snapshot` and `find` use "lines v1" as their only format. `snapshot` saves `<session>-<ticks>.lines.txt` and
  `.records.json` (the raw records, with the ref of every printed line) and returns `{ path, sessionId, lineCount,
  totalLines, approxTokens, truncated, summary { interactive, topTags } }` (was `{ path, elementCount, summary }` over a
  `.json` file). `find` returns `{ lines, count, total, truncated, query, snapshot }` (was `{ nodes, count, ... }`),
  capped at `--max` (default 10) lines in document order. `find` matches the printed fields only (never generated ids or
  classes); `--data-testid` also matches `data-test` and `data-qa`; `--interactive-only` also counts `label`,
  `option`, `summary` and `a` without `href`. Old web `.json` snapshots cannot be queried any more. Mobile is unchanged. <!-- website:text: Web and desktop `snapshot` and `find` use lines v1 as their only format and return `{ path, sessionId, lineCount, … }` and `{ lines, count, total, truncated, query, snapshot }`. Old `.json` snapshots cannot be queried any more. Mobile is unchanged. -->
- A live web `find` (without `--snapshot`) saves the snapshot it queried and returns its path in `snapshot`. <!-- website:skip -->
- Web snapshots are kept per session: the newest 20 pairs (`--keep` changes it); older pairs of that session are deleted on save. <!-- website:skip -->
- The web templates describe the new output and state that the main agent never reads snapshot files. <!-- website:skip -->
- JSON replies of web `snapshot` and `find` write quotes as `\"` (not `\u0022`) and leave apostrophes and angle brackets unescaped, which saves tokens; non-ASCII characters stay `\uXXXX` escapes. <!-- website:skip -->
- Desktop `snapshot` and `find` use "lines v1" as their only format, the same step as web. `snapshot` saves `<session>-<ticks>.lines.txt`
  and `.records.json` and returns `{ path, sessionId, lineCount, totalLines, approxTokens, truncated, summary { interactive, topControlTypes } }`
  (was `{ path, elementCount, summary }` over a `.json` file). `find` returns `{ lines, count, total, truncated, query, snapshot }` (was `{ nodes, count, ... }`),
  capped at `--max` (default 10). `find --name` matches the printed Name (contains), and a live `find` saves the snapshot it queried. Old desktop `.json`
  snapshots cannot be queried any more. The desktop locator specialist resolves through `desktop locator --ref` instead of building an XPath from the
  snapshot; its templates describe the new replies. <!-- website:skip -->
- **The tool needs the .NET 10 runtime** (`net10.0`; was .NET 8). `dotnet tool install -g Bellatrix.Cli` needs the .NET 10 SDK.
  Platform upgrade: Appium.WebDriver 5.1.0 to 9.1.0, Selenium.WebDriver / Selenium.Support 4.23.0 to
  4.55.0, Microsoft.Data.Sqlite and Microsoft.Extensions.Logging.Abstractions to 10.0.16. Session attach by id (desktop,
  mobile and web) and the detached local browser driver were ported to the Selenium 4.55 API with the same behaviour. <!-- website:text: The CLI needs the .NET 10 SDK (it was .NET 8). -->

### Fixed
- `bellatrix desktop start-session` (also `attach-window` and `reattach-session`) with WinAppDriver 1.2 failed with "Bad capabilities. Specify either app or
  appTopLevelWindow": the new-session request was the W3C `capabilities` form with the keys under `appium:options`, and WinAppDriver 1.2 refuses every W3C shape (it
  reads only the legacy `desiredCapabilities` body). For `DriverType = WinAppDriver` the session is now opened with
  `{"desiredCapabilities": {"platformName", "app" / "appTopLevelWindow", …}}` and the driver is bound to the returned session id; NovaWindows requests are unchanged.
  WinAppDriver's JSON Wire element answers (`{"ELEMENT": id}`) are translated to the W3C key Selenium 4 reads; without it every element verb failed with "The specified dictionary does not contain an element reference". <!-- website:text: Desktop `start-session`, `attach-window` and `reattach-session` with WinAppDriver 1.2 failed with "Bad capabilities". -->
- The three CS0618 warnings of the obsolete `WindowsDriver` in `DesktopSessionManager`: the session is created through a thin `AppiumDriver`
  subclass (the pattern `AttachedWindowsDriver` uses) and the new-session request stays exactly as it was. Appium.WebDriver 9.1.0's named replacement,
  `WincoreDriver`, would add a top-level `appium:automationName: "Wincore"`; a test pins the request. <!-- website:skip -->
- Desktop `is-visible` and `is-enabled` answered `false` for any failure, so a missing element (or a driver error) looked like a hidden or
  disabled one. They now answer `false` only for an element that exists and is hidden or disabled; a missing element is
  `element_not_found` and a driver failure is an error with its message. A collapsed control is not in the UI Automation tree, so
  for it `is-visible` is now `element_not_found` instead of `false`. Every desktop element verb also reported any lookup failure
  (not only "no such element") as "Element not found". <!-- website:skip -->
- Desktop `attach-window` / `reattach-session` with a title that contains an apostrophe built a broken XPath; the title is now quoted as an
  XPath string literal. <!-- website:text: A window title with an apostrophe no longer breaks `attach-window`. -->
- Web and mobile `is-visible` and `is-enabled` answered `false` for any failure, so a missing element (or a driver error) looked like a hidden or
  disabled one, as on desktop. They now answer `false` only for an element that exists and is hidden or disabled; a missing element is
  `element_not_found` and any other failure is its own error. The web templates (`execute-scenario`, `execute-spectra-test`,
  `automate-spectra-test`) and the mobile `execute-scenario` skill say that a step asserting "not shown" reads both `false` and
  `element_not_found` as not shown. <!-- website:skip -->
- Desktop `reattach-session` quit the current driver before it looked for the target window, so a window that was not found or an `ambiguous_window` left the session without a live driver. It now finds and verifies the window first and attaches the new driver before disposing the old one: on any of those errors the session stays on the same driver and window and keeps answering. <!-- website:text: Desktop `reattach-session` no longer leaves a session without a live driver when the window is not found; it keeps the session on its window and fails with `reattach_timeout` after 30 seconds at most. -->
- Documented: `close-session` on a desktop session attached to a window (`attach-window`, `reattach-session`) closes that window. <!-- website:skip -->
- Desktop `reattach-session` has a hard time budget (30 s, the documented 15 retries x 2 s; `McpSettings__ReattachTimeoutSeconds` changes it). Finding the window
  and attaching to it run under it, so a driver call that blocks can no longer keep the verb running without end. When it runs out, or the retries are used up without
  finding the window, the verb fails with the new error code `reattach_timeout` (exit 1, `error.details` has `windowTitle` and `budgetSeconds`), and the session is left untouched:
  the stored record and the driver are unchanged, so the next verb (`get-title`) still answers. <!-- website:skip -->

### Known issues
- Desktop `reattach-session` to a second top-level window of the same app (for example a popup) may not find the window with WinAppDriver 1.2, and then ends with
  `reattach_timeout` after the budget; the session stays on its window. Fixed in 3.3.1. <!-- website:text: Desktop `reattach-session` to a second top-level window of the same app (a popup, for example) may not find the window with WinAppDriver 1.2; it ends with `reattach_timeout` and the session stays on its window. -->

## [3.2.0] - 2026-11-25

### Added
- `.bellatrix/config.json`: the project settings for your repository (the test project per domain: path, name, root
  namespace or base package, build command; and the test-case folder), with a JSON schema
  (`schemas/bellatrix-config.v1.schema.json`, `"version": 1`). Commit it. Its `$schema` points at the schema in the
  release tag (`…/BELLATRIX-Agent/v<version>/schemas/…`), so it never changes under you.
- `bellatrix init` finds the BELLATRIX test project per domain (C# `*.csproj`, Java `pom.xml` / `build.gradle`,
  TypeScript `package.json` that reference BELLATRIX; the framework's own projects are skipped), proposes it and, in
  a terminal, asks you to confirm. New flags `--project <path>` / `--project desktop=<path>,web=<path>` and
  `--test-cases-dir <dir>` (default: SPECTRA's `tests.dir`, else `test-cases`). Without a terminal, several
  candidates are a usage error (exit 2) and nothing is written.
- `bellatrix config show` and `bellatrix config validate`.
- The init JSON has a `config` field (path, status, values, commit, warnings).
- `docs/contributing/RELEASE-CHECKLIST.md`; the release workflow checks that the tag serves the config schema before
  it publishes anything.
- Published on NuGet.org: `dotnet tool install -g Bellatrix.Cli`. The release workflow pushes the package with
  NuGet Trusted Publishing (no long-lived API key) and still attaches the `.nupkg` and its `.sha256` to the GitHub
  release.

### Fixed
- The skills no longer hard-code a sample project (`Demo.DesktopTests`, `MyProject.WebTests`, `demo-desktop-tests`,
  `my-web-tests`, …) or its build command. They use `{project.*}` placeholders from `.bellatrix/config.json` and ask
  you when it has no project.
- One test-case convention in every skill: `{testCasesDir}/{suite}/TC-{id}.md`. Previously some skills read
  `tests/{suite}/…` and others `test-cases/{suite}/…`. The folder is recorded in `.bellatrix/config.json`
  (default: SPECTRA's `tests.dir`, else `test-cases`).

- Skill wording that predates the CLI: the desktop skills no longer say a "driver server" or the CLI manages the
  driver (the user runs it; the CLI reports `driver_unreachable`), `reattach-session` is described correctly (a new
  driver session id under the same `--session` name), and garbled sentences in the desktop SPECTRA skill are fixed.
- The C# desktop batch flow no longer says "build → run → fix-if-failing"; like the rest of the skills it is build
  only and the user runs the tests.
- The desktop generator agent's frontmatter no longer lists made-up tool ids (and no test-running tools).
- TypeScript skills call the BELLATRIX-JavaScript test runner as `npx bellatrix ./tests …`, so it is not confused
  with the .NET `bellatrix` CLI.

### Changed
- `--no-interaction` now has an effect: `init` is the one command that may prompt, and only in a terminal. Ending input at
  the prompt (Ctrl+C, Ctrl+Z, a closed terminal) cancels `init` with nothing written.
- `init` contract rule R9: re-running `init` / `update-skills` never overwrites `.bellatrix/config.json` without
  `--regenerate`; missing values are merged in, an invalid file is left untouched.

## [3.1.4] - 2026-10-28

Released on GitHub Releases (NuGet.org package coming soon). Install it with
[docs/INSTALL-PREVIEW.md](https://github.com/AutomateThePlanet/BELLATRIX-Agent/blob/main/docs/INSTALL-PREVIEW.md).

### Added
- `docs/INSTALL-PREVIEW.md`: download, integrity check, install, update, uninstall and troubleshooting for the preview
  package.
- Release workflow (`.github/workflows/release.yml`): pushing a `v*` tag builds, runs the unit tests, packs, and
  creates a GitHub release (marked Latest) with the `.nupkg`, its `.sha256` file and the release notes from this changelog.

### Changed
- The README, the NuGet README and the website show what is supported: a language × domain table (✓ / —) and the
  nine agents with the files `bellatrix init --agent <name>` writes. Verification status (READY/PARTIAL, live-check
  notes) is no longer shown there.
- `docs/support-matrix.json` (schema 2): public fields `languages`, `domains`, `agents`, `support`, `footnotes`, plus an
  `internal` block with the per-cell status and evidence. `scripts/gen-readme-matrix.ps1` and
  `scripts/export-website-data.ps1` read only the public fields; the website export no longer copies `internal`.
- The live and language verification checklists and the conformance report moved to `docs/contributing/` and are
  linked from CONTRIBUTING.md only.

## [3.1.3] - 2026-10-28

### Fixed
- `--help`, `-h` and `help` on any command print that command's help and exit 0 with no side effects. Previously
  `bellatrix init --help` ran a real install, and a verb with `--help` ran the verb.

### Added
- Per-command help: `bellatrix <command> --help`, `bellatrix <domain> <verb> --help`, `bellatrix help <command>` and
  `bellatrix help <domain> <verb>`; add `--json` for the machine-readable form.

## [3.1.2] - 2026-10-27

### Added
- Public repository with CI, contribution guide, architecture notes and a public-safety guard test.
- Package metadata for NuGet.org: readme, icon, Apache-2.0 license, project and repository URLs, SourceLink.

### Changed
- Template and documentation examples use public sample apps only (Windows Calculator, Notepad, the BELLATRIX demo
  shop, ApiDemos).
- Scripts no longer assume machine-specific default paths (`-Website`, `-Apk` / `BELLATRIX_E2E_APK`).

### Removed
- A hidden, deprecated alias for a former single-purpose template command. Use
  `bellatrix init --template-source <dir> --prefix <prefix>`.

## [3.1.0] - 2026-10-27

### Added
- Three more AI agents: Antigravity CLI (`--agent antigravity`, alias `agy`), Kiro CLI (`--agent kiro`) and OpenCode
  (`--agent opencode`), for nine in total.
- A paid-usage notice per agent in the agent conformance harness.

### Changed
- **Behavior change:** `take-screenshot` saves a PNG under `.bellatrix/screenshots/` (or `--out <file>`) and returns
  `{path, width, height}`; the base64 image is returned only with `--inline`.
- Web and mobile snapshot summaries count interactive elements with their own domain's rules (web: `button`,
  `a[href]`, `input`, `select`, `textarea` and interactive ARIA roles).
- Gemini CLI is documented as enterprise-only (Gemini Code Assist).

### Fixed
- `init` no longer fails when an agent's MCP config file is not valid JSON; such files are left untouched.

## [3.0.1] - 2026-10-27

### Added
- `bellatrix help [--json]` and `bellatrix <domain> help [--json]`, generated from the same command registry the
  router uses.
- `BELLATRIX_TRACE=<file>`: one JSON line per invocation (`--text` values redacted, context-heavy calls flagged).
- Live CLI end-to-end suite (`scripts/run-e2e.ps1`), headless agent conformance harness
  (`scripts/agent-conformance.ps1`) and `docs/support-matrix.json` as the single source of the support matrix.
- `bellatrix init --template-source <dir> [--prefix <p>]` to render your own skill and agent templates with the same
  contract.

### Fixed
- The local chromedriver now matches the installed Chrome.
- A piped `web start-session` no longer hangs.
- `init`, `help` and `version` no longer create `.bellatrix/sessions.db`.

## [3.0.0] - 2026-10-26

### Added
- `--agent` × `--language` × `--domains` scaffolding: native layouts for Claude Code, GitHub Copilot, Cursor, Devin,
  Codex CLI and Gemini CLI; BELLATRIX skills for C# and Java (desktop, web, mobile) and TypeScript (web), each
  compile-verified against the framework source.
- Support matrix (language × domain × agent) in the README.

[3.3.0]: https://github.com/AutomateThePlanet/BELLATRIX-Agent/releases/tag/v3.3.0
[3.2.0]: https://github.com/AutomateThePlanet/BELLATRIX-Agent/releases/tag/v3.2.0
[3.1.4]: https://github.com/AutomateThePlanet/BELLATRIX-Agent/releases/tag/v3.1.4
[3.1.3]: https://github.com/AutomateThePlanet/BELLATRIX-Agent/releases/tag/v3.1.3
[3.1.2]: https://github.com/AutomateThePlanet/BELLATRIX-Agent/releases/tag/v3.1.2
