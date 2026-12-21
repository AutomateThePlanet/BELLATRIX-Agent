---
title: BELLATRIX Desktop - Execute Test Scenario
description: Skill for executing desktop test scenarios using the bellatrix desktop CLI to interact with live Windows applications via WinAppDriver.
tags: [BELLATRIX, desktop, CLI, scenario-execution, WinAppDriver]
---

# Execute Desktop Test Scenario

Use the bellatrix desktop CLI (`bellatrix desktop` CLI) to interact with a live Windows application, capture UI snapshots, and validate test steps before generating code. The CLI runs no model and holds no credentials — all locator intelligence is yours, delegated to the isolated locator specialist.

> **MANDATORY — context economy:** `snapshot` returns only a compact reference to a snapshot on disk. NEVER load a full UI tree into this conversation: never `snapshot --inline`, never `get-page-source` (the CLI blocks both with `context_guard`, and the main agent never passes `--allow-large`). Delegate every locator to the isolated **locator specialist**.

---

## Phase 1: Session Setup

### Driver Backend — the User's Job, NOT Yours

The user runs WinAppDriver at `http://127.0.0.1:4723` (or the `McpSettings__ServerUrl` environment variable); it is the default, so nothing needs configuring. Alternative: Appium with the NovaWindows driver on the same URL, selected with `McpSettings__DriverType=NovaWindows`. The `bellatrix desktop` CLI only connects to it — it never starts or stops a driver, and **neither do you**: do NOT start, stop, or probe any driver process yourself.

**FORBIDDEN actions:**
- Running `Get-Process -Name "WinAppDriver"` / `Get-Process -Name "Appium"` to check state
- Running `Start-Process "WinAppDriver.exe"` or `appium` from a terminal
- Launching any driver executable via `run_in_terminal`, `execute/runInTerminal`, or any shell tool
- "Warming up" the driver before calling `bellatrix desktop start-session`

**Correct behavior:** Call `bellatrix desktop start-session` / `bellatrix desktop attach-window` directly. If the CLI returns the error code `driver_unreachable` ("Could not reach the desktop driver. Start your driver at http://127.0.0.1:4723 and try again."), the driver is not running — **ask the user to start it**. Do not try to start it yourself. Example message:

> "bellatrix cannot reach the desktop driver at 127.0.0.1:4723. Please start WinAppDriver and let me know when it's up."

Then retry `bellatrix desktop start-session` once the user confirms.

### Start a New Session

**Prefer configured apps** (`McpSettings__Apps__<n>__Name` / `__Path` environment variables). Call `bellatrix desktop list-apps` first to see the configured names; then start by name, choosing a short `--session` name of your own for this run (e.g. `calc`):

```
bellatrix desktop list-apps --json
bellatrix desktop start-session --app calculator --session calc --json
```

If no name is given, the default-marked configured app is used:

```
bellatrix desktop start-session --session calc --json
```

For ad-hoc apps that aren't configured, pass `--app-path` directly:

```
bellatrix desktop start-session --app-path "<appPath>" --session calc --json
```

Or attach to a running window:
```
bellatrix desktop attach-window --window-title "<title>" --session calc --json
```

`attach-window` and `reattach-session` pick the window whose title **equals** `--window-title`. Only when no window has exactly that title do they take the one window whose title **contains** it. If several windows contain it and none equals it, or several windows have exactly that title, the call fails with `ambiguous_window` and `error.details.candidates` lists their full titles: repeat it with the full title of the one you mean (several windows with the identical title cannot be told apart: ask the user to close the one they do not mean). Never guess.

The session is addressed by the `--session <name>` you chose, not by the real driver `sessionId` the JSON response also reports. Every later CLI invocation is a **separate process** — no daemon — so pass that same `--session <name>` again; the CLI resolves it back to the live driver session for you. You never need to copy the real `sessionId` around yourself.

**Multiple sessions in parallel.** Each `--session` name is one app session. To work with several apps in the same scenario, call `bellatrix desktop start-session --app <name> --session <yourName>` once per app, each under its own `--session` name, and route later calls by that name. There is no "switch app" verb — switching is just routing the next call to the right `--session`.

If either call returns `driver_unreachable`, follow the rule above — ask the user to start the driver; never start it yourself.

### Handle Splash Screens / Loading Windows

Applications with splash screens or delayed loading may cause the session to attach to a temporary window (the splash). When the splash closes and the main window opens, subsequent calls will fail with **"UI no longer available"** or **"the parent window has closed"**.

**Recovery:**
```
bellatrix desktop reattach-session --session calc --window-title "<main window title>" --json
```

This re-derives the same `--session` against the new main window. Continue using the same `--session` name after this call. The window is found and checked first: if it is not found or `ambiguous_window` is returned, nothing was replaced, and the `--session` is still live on the window it had (so `get-title` still answers); fix the title and call again.

**When to use:** After `bellatrix desktop start-session`, if `bellatrix desktop get-title`, `bellatrix desktop snapshot`, `bellatrix desktop take-screenshot`, or any other call returns a stale-window error, call `bellatrix desktop reattach-session` with the expected main window title and retry the failed operation.

### Verify the Window
```
bellatrix desktop get-title --session calc --json
bellatrix desktop maximize --session calc --json
```

---

## Phase 2: Capture UI Snapshots (MANDATORY)

**NEVER skip this step.** Every window or dialog you interact with MUST be snapshot first.

```
bellatrix desktop snapshot --session calc --json
```

This returns only a **compact reference** — `{ "path": "<path>", "lineCount": N, "totalLines": N, "approxTokens": N, "truncated": false, "summary": {...} }` — never the full element tree in this context.

### Analyze the Snapshot — via delegation, NEVER inline

**MANDATORY:** Resolve every locator with the **`bellatrix-desktop-locator-specialist`** subagent (send `{ "description", "snapshotPath", "session", "domain": "desktop" }`; it returns up to 3 XPath candidates `{ kind, value, stability, signal }`, each verified on the live window by `bellatrix desktop locator --ref`). Use `candidates[0].value` as `--locator`. After a live miss, delegate again with `"rejected": ["<the value that failed>"]`; on `"lacked": true` ask the user for a hint (window, region, visible neighbour). Never invent an XPath and never pass `--allow-large`. The specialist reads the tree in its own context. For your own narrow lookups use `find` — never dump the whole tree into this conversation:

```
bellatrix desktop find --session calc --snapshot <path> --name "Login" --max 5 --json
bellatrix desktop find --session calc --snapshot <path> --interactive-only --max 10 --json
```
(also `--automation-id`, `--control-type`, `--text`, `--grep <regex>`; `find` returns at most `--max` lines and says `total` and `truncated`)

Locator priority (the specialist follows this):

| Priority | Attribute | Usage |
|----------|-----------|-------|
| 1 (best) | `AutomationId` | Most stable locator — always prefer |
| 2 | `Name` | Visible label text |
| 3 | `ControlType` + `Name` | Combine for disambiguation |
| 4 (last) | `ClassName` | Fallback only |

Also note:
- `IsEnabled` / `IsOffscreen` are state and are not printed in snapshot lines — check them live with `is-enabled` / `is-visible`
- the first word after the ref (`Button`, `Edit`, …) is the `ControlType` — it maps to the BELLATRIX component type (see component mapping below)

### Optional: Screenshot for Visual Context
```
bellatrix desktop take-screenshot --session calc --out shot.png --json
bellatrix desktop take-screenshot --session calc --locator "//Button[@AutomationId='btnSubmit']" --out button.png --json
```

The second form captures only that element.

---

## Phase 3: Execute Test Steps

Interact with the application using bellatrix desktop CLI commands, following the test scenario:

### Type Text
```
bellatrix desktop type-text --session calc --locator "//Edit[@AutomationId='txtInput']" --text "value" --json
```

### Click Elements
```
bellatrix desktop click --session calc --locator "//Button[@AutomationId='btnSubmit']" --json
```

### Clear Fields
```
bellatrix desktop clear --session calc --locator "//Edit[@AutomationId='txtInput']" --json
```

### Double-click and Right-click
```
bellatrix desktop double-click --session calc --locator "//ListItem[@Name='Report.docx']" --json
bellatrix desktop right-click --session calc --locator "//ListItem[@Name='Report.docx']" --json
```

These two exist for **live execution only**. The BELLATRIX desktop components have no double-click or right-click method, so the test code you generate afterwards must not
call one: it uses only the framework API that exists (see the components skill and the validated APIs), never a name made up from these verbs. If a step cannot be written
with the framework's API, say so in the test's report instead of inventing a method.

### Check, Uncheck and Select
```
bellatrix desktop check --session calc --locator "//CheckBox[@AutomationId='chkAgree']" --json
bellatrix desktop uncheck --session calc --locator "//CheckBox[@AutomationId='chkAgree']" --json
bellatrix desktop select --session calc --locator "//ComboBox[@AutomationId='cmbFruit']" --text "Banana" --json
```

`check` and `uncheck` read the box first and click only when it is not already in the wanted state; the reply says `changed`. `select` opens a combo box, clicks the item whose
`Name` is exactly `--text`, and checks what the control shows (`verified`); it also works on a list box. An item that is not in the UI tree (a list scrolled out of view) is
`element_not_found`. The test code uses the BELLATRIX components for check boxes and combo boxes, which have their own methods for this.

### Wait for a Condition
```
bellatrix desktop wait-visible --session calc --locator "//Text[@AutomationId='lblDone']" --timeout-ms 10000 --json
bellatrix desktop wait-enabled --session calc --locator "//Button[@AutomationId='btnNext']" --timeout-ms 10000 --json
bellatrix desktop wait-gone --session calc --locator "//ProgressBar[@AutomationId='busy']" --timeout-ms 10000 --json
```

The condition is checked every 250 ms; `--timeout-ms` defaults to 10000. A collapsed control is not in the UI tree, so `wait-visible` keeps polling until it appears. If the
condition does not hold in time, the reply is the error `wait_timeout` with `details` `{condition, timeoutMs}`. The wait verbs are for the live run; the test code you generate uses the
framework's own waits.

### Read Values
```
bellatrix desktop get-text --session calc --locator "//Text[@AutomationId='lblResult']" --json
bellatrix desktop get-attribute --session calc --locator "//Button[@AutomationId='btn']" --attribute IsEnabled --json
```

### Check State
```
bellatrix desktop is-visible --session calc --locator "//Text[@AutomationId='lblError']" --json
bellatrix desktop is-enabled --session calc --locator "//Button[@AutomationId='btnNext']" --json
```

`false` means the element exists and the driver reports it as not displayed, or as disabled. An element that is not there is the error `element_not_found` (as for `click`, `type-text`, `clear`, `get-text` and `get-attribute`), never `false`. A collapsed or removed control is not in the UI Automation tree at all, so for it `is-visible` is `element_not_found`: that means "not shown"; for any other reason, re-snapshot and resolve the locator again.

### When a Verb Fails: Read the Error Code

A failed verb prints `{ "error": { "code", "message" } }` and exits non-zero. Act on the code; never guess past it:

| Code | What to do |
|------|------------|
| `element_not_found` | The element is not in the UI tree (a collapsed control is not either). In a step that asserts "not shown" that is the expected result; otherwise re-snapshot and re-delegate to the locator specialist (`"rejected": ["<the xpath that failed>"]`). |
| `stale_element` | The window changed after the element was found. Find the element again (fresh snapshot, locator specialist) and retry once. |
| `element_not_interactable` | Disabled, hidden or off screen. Wait for it (`wait-visible` / `wait-enabled`) or scroll it into view, then retry once. |
| `invalid_selector` | The XPath is malformed. Re-delegate to the locator specialist with `"rejected": ["<the xpath>"]`; never repair an XPath by hand. |
| `no_such_window` | The window the session was on is closed. `list-sessions`, then `attach-window` / `reattach-session` to a window that is open. |
| `javascript_error`, `driver_error` | Report the driver's message as it is. Do not guess a cause and do not retry blindly. |
| `wait_timeout` | A `wait-*` verb's condition did not hold in time. Report the condition and the timeout (`error.details`: `condition`, `timeoutMs`); do not raise the timeout silently. |

### IMPORTANT: Re-snapshot After Navigation

After any action that changes the window (clicking a tab, opening a dialog, navigating to a new view):
```
bellatrix desktop snapshot --session calc --json
```

---

## Phase 4: Close Session (MANDATORY)

**You MUST close the session before proceeding to code generation.** The execution phase ends here — no bellatrix desktop CLI commands should be called after this point.

```
bellatrix desktop close-session --session calc --json
```

Verify the session is closed:
```
bellatrix desktop list-sessions --json
```
The closed session should no longer appear in the list. If it does, call `bellatrix desktop close-session` again.

**`close-session` on a session attached to a window (`attach-window`, `reattach-session`) closes that window** (measured with WinAppDriver 1.2: ending the driver session closes the window it was attached to). Close such a session only when you are done with that window, and never close the session of the application's main window until the whole scenario has finished.

**DO NOT proceed to code generation until the session is closed.**

---

## Phase 5: Record Findings

After closing the session, compile the results from your execution:

1. **Validated XPath locators** — only XPaths confirmed working via the bellatrix desktop CLI interaction
2. **Element-to-component mapping** — which ControlType maps to which BELLATRIX component
3. **Window transitions** — which actions navigate between windows/dialogs
4. **Test data used** — input values, expected outputs
5. **Assertions needed** — what should be validated in the generated test

---

## XPath Rules for Desktop (WinAppDriver)

### PascalCase is REQUIRED
WinAppDriver uses PascalCase for all element tags and attributes:

| CORRECT | WRONG |
|---------|-------|
| `//Button[@AutomationId='btn']` | `//button[@automationid='btn']` |
| `//Edit[@Name='Username']` | `//edit[@name='Username']` |
| `//CheckBox[@AutomationId='chk']` | `//checkbox[@AutomationId='chk']` |

### NEVER Use
- Position-based: `//Button[1]`
- Complex functions: `contains()`, `normalize-space()`
- Lowercase tags or attributes

---

{{> lang:component-mapping}}
## Output

After completing scenario execution, provide:

```
## Execution Log
- Started session: <name> (sessionId <id>, app: <appPath>)
- Captured snapshot: <windowName> (<N> elements; locators via specialist)
- Executed: <action description>
- Captured snapshot: <nextWindow> (<N> elements)
- ...
- Closed session

## Validated Locators
| Element | XPath | Component Type | Purpose |
|---------|-------|---------------|---------|
| ... | ... | ... | ... |

## Windows/Views Visited
1. <WindowName> — <description>
2. ...

## Test Data
- Input: ...
- Expected: ...
```

This output feeds directly into the **Generate Desktop Test Code** skill.
