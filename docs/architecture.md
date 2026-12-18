# Architecture

BELLATRIX Agent splits test automation between an **AI coding agent** that reasons and a **model-free CLI** that acts.
This page describes the roles, the session model, how the agent's context is kept small, the contract `bellatrix
init` follows, and how each AI agent gets its own native layout.

## Roles

| Part | Does | Never does |
|---|---|---|
| Your AI coding agent | reads the scaffolded skills, plans the scenario, calls `bellatrix` commands, writes page objects and tests | drive a browser, app or device directly |
| Locator specialist subagent (`bellatrix-<domain>-locator-specialist`) | reads one saved snapshot in its own isolated context and returns **one** locator | return the UI tree to the main agent |
| `bellatrix` CLI (`src/Bellatrix.Cli`) | parses the command, re-attaches the session, calls the engine, prints one line of JSON | run an AI model, hold credentials, start WinAppDriver/Appium/emulators |
| Execution engine (`src/Bellatrix.Execution`) | WinAppDriver / Selenium / Appium sessions, snapshots, narrow queries | know about agents or templates |
| Driver servers | WinAppDriver, Appium, a Selenium server or a local browser driver | — |

## Session model — no daemon

Every `bellatrix` invocation is a separate process. `start-session` creates the driver session and stores it in
`.bellatrix/sessions.db` (SQLite, in the current directory) under a **logical name per domain**
(`--session w1`). Each later command looks the name up and **re-attaches to the existing driver session by id**; no
new session is created and no background process is kept.

- Sessions are scoped per domain, so the same name can be used for desktop and web at once.
- Idle sessions are pruned after 10 minutes (desktop: the configured new-command timeout, default 10);
  `<domain> list-sessions` prunes and lists one domain, `bellatrix sessions [--prune]` all of them.
- For web, the CLI can start a local browser driver that matches the installed browser and stops it at
  `close-session`; with `--remote-url` it uses your Selenium server and never stops it. WinAppDriver, Appium and
  devices are always yours to run.

## Context economy

An AI agent's context is its scarcest resource; a full UI tree can be hundreds of kilobytes. So:

1. `bellatrix <domain> snapshot` writes the tree to `.bellatrix/snapshots/<session>-<ticks>.json` and returns only
   `{ path, elementCount, summary }` (the summary counts interactive elements per the domain's rules); this is what **mobile** does. **Web and
   desktop** write the "lines v1" pair instead (`<session>-<ticks>.lines.txt` + `.records.json`, [snapshot-lines-v1.md](snapshot-lines-v1.md)),
   return `{ path, lineCount, totalLines, approxTokens, truncated, summary }` and keep the newest 20 per session
   (`--keep`). The records file is what `bellatrix web locator --ref <nK>` and `bellatrix desktop locator --ref <nK>` resolve against (candidates verified live; web shadow DOM via `shadowPath` and the element verbs' `--shadow-path`); the main agent never reads either file.
2. The agent hands a description plus `snapshotPath` to the locator specialist subagent, which returns up to 3 candidates
   (`{ref?, domain, candidates[{kind, value, shadowPath?, stability, signal}], lacked, note?}`, the same shape for web,
   desktop and mobile). Web and desktop candidates come from `locator --ref` and are verified on the live page or window; the main agent
   uses `candidates[0]`, re-delegates with `rejected` after a live miss, and asks the user when `lacked` is true.
3. Where an agent has no subagents, it uses `bellatrix <domain> find --snapshot <path> --name|--text|--grep …`,
   which returns only the matching nodes (web and desktop: at most `--max` lines, default 10, with `total`/`truncated`; a live
   `find` saves the snapshot it queried and names it, so printed refs stay resolvable).
4. `snapshot --inline`, `get-page-source` and `take-screenshot --inline` are blocked by the CLI (`context_guard`) unless
   `--allow-large` is passed, and web `execute-js` withholds a result over 1000 characters the same way; the main
   agent never passes `--allow-large`. `take-screenshot` saves a PNG and returns `{ path, width, height }` by default.
5. `BELLATRIX_TRACE=<file>` logs one JSON line per invocation and flags context-heavy calls, so a run can be audited.

Every scaffolded instruction fragment makes this mandatory: delegate, or query narrowly — never read a snapshot or
page source into the main context.

## The `init` contract (R1–R9)

`bellatrix init` writes into a repository that belongs to someone else, so it follows these rules:

| Rule | Meaning |
|---|---|
| R1 | Human-owned instruction files (`CLAUDE.md`, `AGENTS.md`, `GEMINI.md`) are never rewritten; BELLATRIX adds exactly one line or one `<!-- >>> bellatrix >>> -->` block. |
| R2 | All BELLATRIX instructions live in one fragment it owns: `.bellatrix/bellatrix.instructions.md` (or the agent's native always-on rule/steering file). |
| R3 | Registration is idempotent: one `@import` line (or one marker block), added once, replaced in place. |
| R4 | Skills are written as `<skills-dir>/bellatrix-<domain>-<name>/SKILL.md` (Agent Skills format: `name` = folder). |
| R5 | Subagents get prefixed, globally unique names (`bellatrix-<domain>-locator-specialist`, `…-system-tests-generator`). |
| R6 | A per-agent manifest (`.bellatrix/manifest.<agent>.json`) records a SHA-256 per owned file; on a re-run a file you edited is skipped and reported, and so is a file at a scaffold path that no manifest records (exit code 3), unless you pass `--regenerate`, which overwrites it and lists every overwritten path. A file that is not recorded but identical to the template is recorded, not rewritten. Hashes ignore CRLF/LF differences. |
| R7 | No MCP server is registered. `init` only removes BELLATRIX's own stale MCP keys from the agents' MCP config files and keeps every other entry. |
| R8 | Re-runs are idempotent inside the BELLATRIX namespace only; files of other tools and of other agents are never touched. `add-domain` only adds the files of its domain (and re-renders the shared fragment, hash-gated); it never changes another domain's files. |
| R9 | `.bellatrix/config.json` (your test project per domain and the test-case folder; format `schemas/bellatrix-config.v1.schema.json`) is created once and then belongs to you: a re-run only merges in missing values (a new domain, a missing project) and never overwrites it without `--regenerate`; an invalid file is left untouched. It is not in the manifests and is never removed. The skills contain no project names or paths; they read this file (and stop and ask when it is missing or invalid). |

A custom template folder (`--template-source <dir> --prefix <p>`) follows the same rules in its own namespace
(`.bellatrix/<p>.instructions.md`, `<p>-…` names, `.bellatrix/<p>-manifest.<agent>.json`). It does not read or write
`.bellatrix/config.json`.

### State: what the manifests record, and the commands that use it

Everything `init`, `add-domain` and `verify` know about a project lives in the manifests; `.bellatrix/config.json` stays yours.
A manifest (format "2.6", older ones still load) adds to the file list:

| Field | Meaning |
|---|---|
| `language` | the language the agent was scaffolded with |
| `domains` | the domains whose files it holds (derived from the recorded files on every write) |
| `cli` | the `bellatrix` version that wrote it |
| `framework.detected` | the BELLATRIX framework the test project used at that time: `submodule@<sha>[+<tag>]`, `package:<id>@<version>` or `unknown` |
| `framework.templatePin` | the ref in `framework-pins.json` the templates were checked against (embedded in the CLI) |

Manifests of different agents may disagree (for example after `add-domain api --agent cursor`); `verify` reports the
difference per agent and `add-domain` defaults to every agent that has a manifest.

| Command | Reads | Writes | Exit codes |
|---|---|---|---|
| `init --dry-run` | everything `init` reads | nothing | 0; same usage errors (2) as the real run |
| `init` | templates, config, project files, manifests | skills, subagents, fragment, manifests, one host line or block, config (first run: created; later: missing values merged) | 0; 1 error; 2 usage (unknown agent, language or domain, ...); **3** files that are not BELLATRIX's were skipped |
| `init --adopt` | as `init`, plus the project file's test framework | as `init`; never project code | 2 `adopt_refused` when no test project, no supported test framework, or several languages |
| `add-domain <domain>` | manifests, config, templates | that domain's files for the chosen agents, the fragment, the manifests, `domains.<domain>` in the config | 0; 1 not initialized or config invalid; 2 usage (including TypeScript + api); **3** its own files collide, nothing written |
| `verify` | manifests, config, files, the agents' `bellatrix-*` folders, project files, git ref files | nothing | 0 consistent (warnings allowed); 1 problems (or warnings with `--strict`) |

`verify` runs the `init` planner in dry-run mode per agent, so "modified" and "outdated" mean what `init` would do about the file.
It needs no network: the framework version comes from `.gitmodules` and the submodule's git files (the checked-out commit), or from
the package reference. A pin that is a commit is compared as it is. A pin that is a tag (annotated or lightweight, loose or packed)
is resolved to its commit with `git rev-parse <tag>^{commit}` in the framework checkout, a local read-only command; if `git` is not
on the PATH or the checkout has no such tag it compares as `unknown`, never `differs`. A package version is not a release tag (the
Java artifact of release 4.7.1.0 is `1.0`), so it also compares as `unknown`.

### How `init` finds your test project

For every selected domain without a recorded project, `init` takes `--project` (one path for every domain, or
`desktop=<path>,web=<path>`), else scans the repository (6 levels, skipping `bin`, `obj`, `node_modules`, `target`,
dot-folders) for projects that reference that domain's BELLATRIX package: `Bellatrix.Desktop`, `Bellatrix.Web` /
`Bellatrix.Playwright`, `Bellatrix.Mobile` (C#); `solutions.bellatrix:bellatrix.desktop|web|playwright|android|ios`
(Java); `@bellatrix/web` / `@bellatrix/appium` (TypeScript). Projects named `Bellatrix.*` / `bellatrix*` /
`@bellatrix/*` are the framework itself (for example a vendored copy) and are skipped.

- One candidate, or several of which exactly one has the domain in its name, is proposed.
- In a terminal (stdin, stdout and stderr all interactive, no `CI`, no `--no-interaction`, no `--dry-run`) `init`
  asks you to confirm, pick a number or type a path; the questions go to stderr, so stdout stays JSON.
- Otherwise several candidates are a usage error (exit 2, nothing written) that names them; none leaves the domain
  empty with a warning, and the skills ask you.

The test-case folder is `--test-cases-dir`, else SPECTRA's `spectra.config.json` `tests.dir`, else `test-cases`.

## Provider emitters

Content is provider-neutral (`src/Bellatrix.Cli/Templates/`):

- `bellatrix-instructions.md` — the fragment, with one block per domain;
- `core/<domain>/…` — the language-agnostic part of each skill and agent (CLI flow, locator ladder, SPECTRA bridge);
- `lang/<language>/<domain>/…` — the language part (framework API, code, build command), included at
  `{{> lang}}` / `{{> lang:<section>}}` markers.

The `api` domain (API tests as code, C# and Java only) is different from the three UI domains: it has no CLI verb group, no
snapshot and no locator specialist, so it ships 9 skills and one generator subagent and nothing else. A language without an
API module (TypeScript) has no `lang/<language>/api` files; `LanguageSelection.NoModule` makes the default skip the domain with one
line and an explicit `--domains api` fail. The fragment's UI paragraphs sit in a `desktop,web,mobile` block, so an api-only
selection does not tell the agent to drive a UI.

Placement is per agent: one `AgentEmitter` subclass per agent in
`src/Bellatrix.Cli/Scaffolding/Emitters/ProviderEmitters.cs`, registered in `AgentSelection.All`. An emitter decides
only **where** each piece goes and **which frontmatter** the agent's loader expects:

- the fragment path and wrapper (e.g. Cursor `.mdc` with `alwaysApply`, Kiro steering with `inclusion: always`), or
  a host registration (Claude's `@import` line; the shared `AGENTS.md` pointer block);
- the skill directories the agent reads — the planner writes each skill once per set of agents that share a
  directory (`.claude/skills`, `.agents/skills`, …) and reports unavoidable duplicates as a warning;
- the subagent path and format (Markdown frontmatter, Codex TOML, Antigravity folder form) and the tool restriction
  that makes locator specialists read-only + shell;
- the MCP config files to clean and the repo markers used for auto-detection.

Everything else — the agent list in help, the conformance harness, the support matrix — is derived from
`AgentSelection.All`, `scripts/conformance/agents.json` and `docs/support-matrix.json`, and tests keep them equal.

## Verification levels

| Level | What | Where |
|---|---|---|
| Unit | routing, help drift, emitters + golden files, session store, snapshot queries, fixtures, public-safety guard | `tests/Bellatrix.Cli.Tests` (CI) |
| L1 | the installed CLI against real drivers, every step a separate process | `tests/Bellatrix.Cli.E2E`, `scripts/run-e2e.ps1` |
| L2 | each agent headless: discovers the skills and delegates locator work on recorded snapshots | `scripts/agent-conformance.ps1` → `docs/contributing/conformance-report.md` |
| L3 | a human runs a full golden path per language × domain × agent | `docs/contributing/LIVE-VERIFICATION-CHECKLIST.md` §C (see [CONTRIBUTING.md](../CONTRIBUTING.md)) |
