# Snapshot format "lines v1"

A compact, line-oriented description of a web page (or a Windows UI window, see "Desktop (UIA)") for an AI agent that has to choose a locator. One element per line,
a few stable signals per element, no state. It replaces the JSON snapshot that lists every visible element with its
class string and full `innerText`. This page is the specification; the code is
`src/Bellatrix.Execution/Snapshots/Lines/`. The web and desktop `snapshot` and `find` commands use it as their only format
(mobile snapshots are unchanged); see "In the commands" and "Desktop (UIA)" below.

## Two parts

| Part | Where | Does |
|---|---|---|
| Collector | `snapshot-lines-collector.js` (embedded resource, `SnapshotLinesCollector.Script`) | Runs in the page. Walks `document.body` in **document order**, enters **open** shadow roots (and slots, in rendered order), and returns raw records: tag, the attributes below (raw values), own text, `textContent` for interactive elements only, a visible flag, the shadow host chain. It skips `script`, `style`, `template`, `display:none` subtrees and hidden inputs, and makes no other decision. |
| Formatter | `SnapshotLinesFormatter`, `VolatilityRules` (plain C#) | Raw records to lines. Knows nothing about a browser, so it can be reused unchanged. |

## Line

```
<ref> <tag> <key>=<value> ... {<text>}
<ref> [S:<host>[><host>...]] <tag> <key>=<value> ... {<text>}      (inside shadow DOM)
```

- **ref**: `n1`..`nN` in document order, counted over the printed lines. It is a handle for talking about a line, never a
  locator: it is only valid for the page state it was taken from.
- **[S:...]** the enclosing shadow hosts, outermost first, between **literal square brackets**
  (`[S:app-shell>user-card]`). A host is printed as `tag#id` when it has an id that is not generated (and has no space, `>`,
  `#`, `[` or `]`), else as its tag: `[S:div#basicShadowHost]`, `[S:gen-host]`. Absent outside shadow DOM.
- **keys**, full names, in this order, each only when present: `id` (not generated), `data-testid`, `data-test`,
  `data-qa`, `aria-label`, `role`, `name`, `placeholder`, `type` (`input` and `button` only), `href` (cut at 60),
  `for` (not generated), `class` (non-generated tokens, at most 3). Values with a space, `"` or `\` are quoted
  (`aria-label="Open menu"`; inside quotes `"` and `\` get a backslash).
- **text** in braces: the element's **own** text nodes, concatenated; for an interactive element without own text, its
  `textContent`. Both are DOM text, never CSS-rendered text, so `text-transform: uppercase` does not change what is
  printed. Whitespace is collapsed, then cut at 80 characters (`...` marks a cut, same for `href`). Interactive means `button`,
  `a`, `input`, `select`, `textarea`, `label`, `option`, `summary`, or a role of `button`, `link`, `tab`, `menuitem`,
  `checkbox`, `radio`, `option`, `switch`. `select` and `textarea` print no text (see below).
- A keyless element that only repeats text already shown by the interactive element containing it
  (`button > span > span`) is dropped. Text is never copied onto an ancestor, so a wrapper never repeats its leaf.
- An element with **no kept key and no text** is dropped (an anonymous wrapper), as is anything not visible.

```
n13 button data-testid=login-submit type=submit class="MuiButton-root btn-primary" {Sign in}
n2 [S:app-shell] button id=shell-menu aria-label="Main menu" {Menu}
n4 [S:app-shell>user-card] input aria-label="Search users" placeholder="Search users" type=text
```

## Generated tokens

An `id`, a `for` value or a class token produced by a tool changes on the next build or render and is a decoy for a
locator, so it is never printed. `VolatilityRules` is a named regular-expression rule set (not a list of labels):

| Rule | Examples |
|---|---|
| `emotion` | `css-1m3qz4e`, `css-0` (the hash has a digit: `css-grid` survives) |
| `styled-components`, `styled-jsx` | `sc-bdVaJa`, `sc-1a2b3c`, `jsx-1234567890` |
| `css-module` (`Name_x__hash`, any middle length) | `Button_root__3xK9a`, `Header_navigationItemLarge__x7Fk2` |
| `css-module-legacy` (`Name__x___hash`) | `Button__root___3xK9a` |
| `css-module-dashes` (`name--hash`) | `btn--a1b2c3d`, `Layout-module--container--1a2B3` |
| `angular-scope`, `angular-animation-state` | `_ngcontent-ng-c18012`, `_nghost-ng-c29276`, `ng-tns-c27-1` |
| `vue-scoped` | `data-v-7ba5bd90` |
| `react-useid` (ids) | `:r0:`, `radix-:r1:`, `«r0»`, `_r_3_` |
| `numeric-suffix` | ids: `input-48213`, `ember1234`, `mui-12345` (3+ digits, separator optional). Classes: `page-item-3342`, `row-1287` (a `-` or `_` then **4+ digits** at the end) |
| `numeric-id`, framework counters (ids) | `42`, `ui-id-3`, `__BVID__12` |
| `hex-suffix` | `widget-3f9a8c7d1e`, `a1b2c3d4`, UUIDs (needs a digit: `deadbeef` survives) |

Hand-written names survive: `btn-primary`, `nav-item`, `is-active`, `block_mod__element`, `btn--primary`,
`MuiButton-root`, `product-28`, and for classes `h1-title`, `col-12`, `grid-2`, `page-item-17`. The class minimum is 4
digits because utility scales use 3 (`w-100`, `duration-300`, `bg-blue-500`); a shorter counter such as `page-item-17` is
not caught. The rules are heuristics: a bare styled-components hash (`kXyZab`, no `sc-`) cannot be told
from a word and is not caught. The `_ngcontent-*`, `_nghost-*` and `data-v-*` markers are attribute **names**, which the
collector never reads; the rules cover the case where one appears as a token.

## Brittle option

`IncludeBrittle` (default off): an **interactive** element that would be dropped, because its only handle is a generated
class (an icon-only `<button class="css-7lk2dd">`), is printed with one `~class=<first generated token>`. The `~` says it
will not survive a rebuild. Non-interactive wrappers are never listed this way, or every styled `div` would be.

## Size guard

`SnapshotLinesFormatter.Format` returns `TotalLines`, `ApproxTokens` (characters / 4, rounded up, of the printed text)
and, with `MaxLines`, the first N lines and `Truncated = true`. Callers must surface `Truncated`; the text carries no marker.

## In the commands

`bellatrix web snapshot` saves a pair under `.bellatrix/snapshots/`, both named `<session>-<ticks>`:

| File | Content |
|------|---------|
| `.lines.txt` | the lines above, one per line (what an agent may read, if it is the locator specialist) |
| `.records.json` | `{ "version": 1, "capturedAtUtc", "url", "includeBrittle", "records": [...] }`: every raw collector record (also the dropped wrappers, with `parent`), plus `"ref": n` on each printed one; `hostIds` (the raw id of each shadow host, parallel to `hostChain`, omitted when no host has one). `url` is the page URL at capture, `includeBrittle` the option the lines were printed with. A later step resolves a ref to an element from it (`web locator`). |

The reply is a reference: `{ path, sessionId, lineCount, totalLines, approxTokens, truncated, summary { interactive, topTags } }`.

- `--keep <n>` (default 20): after saving, older pairs of the same session beyond the newest `n` are deleted. Other sessions, mobile snapshots, old desktop `.json` snapshots and any other file are never touched.
- `--max-lines <n>`: caps `.lines.txt` at `n` lines and sets `truncated: true`; the records file and `find` still cover the whole page.
- `--inline`: also returns the lines (context-heavy; the pair is saved anyway).
- `--include-brittle` (also on `find`): print brittle-only interactive elements as `~class=<token>` lines with refs (see Brittle option), so `locator --allow-brittle` can reach them.
- `--grep <regex>` / `--interactive-only`: the pair is always the full page; the reply adds `matches { lines, count, total, truncated, query }`, at most `--max` lines (default 10).

`bellatrix web find` returns `{ lines, count, total, truncated, query { mode, value }, snapshot }`: matching lines in document
order, at most `--max` (default 10); `total` counts all matches. With `--snapshot <path>` (either file of a pair) it needs no driver;
without it, it captures the live page, **saves the pair** (retention applies) and returns its path in `snapshot`, so every ref it printed
can be resolved later. Matching is over the printed fields only, never over generated or unprinted data:

| Filter | Matches |
|--------|---------|
| `--text` | full (uncut) text, `aria-label`, `placeholder`: contains, case-insensitive |
| `--id` | printed `id`: contains |
| `--data-testid` | `data-testid`, `data-test`, `data-qa`: contains |
| `--name` | `name`: contains |
| `--role` | `role`: equals |
| `--grep` | regex, case-insensitive, applied to each printed field separately (tag, each key's value, each printed class token, full text) |
| `--interactive-only` | the interactive lines: links, buttons, inputs, selects, options, textareas, labels, summaries, interactive ARIA roles |

## Locators

`bellatrix web locator --ref <nK> [--snapshot <path>] [--allow-brittle] [--session <name>]` turns one ref into at most three
ranked locator candidates and checks each one on the live page. The ref comes from a saved pair (default: the newest pair of the
session; `--snapshot` accepts either file). The page URL must still be the one the snapshot was taken at (a `#fragment` is
ignored); otherwise the verb fails with `snapshot_stale`. Other error codes: `snapshot_not_found`, `ref_not_found`,
`session_not_found`, `usage`.

Ladder, best first (a rung that does not apply is skipped): `data-testid` / `data-test` / `data-qa`; a static `id`;
`[role='x'][aria-label='y']` (or `tag[aria-label='y']`); `tag[name='x']`; `tag[placeholder='x']`; readable, non-state classes scoped by
tag; then XPath (document level only, never inside shadow DOM): `//tag[@id=//label[normalize-space()='T']/@for]` (own id generated),
`//label[normalize-space()='T']//tag` (wrapped by a label, no usable id), `//tag[normalize-space()='text']` (interactive elements, DOM text up to 80
characters). With `--allow-brittle` a locator built on a generated id or class is appended last, marked `"stability":"brittle"`.

A candidate is returned only when all of these hold on the live page: `unique` (one match in its search context),
`onTarget` (the match is the element of the snapshot line: the collector run on it in single-element mode gives the same tag,
attributes, text and shadow hosts), `nonVolatile`, `nonPositional` (no `:nth-child`, `[2]`, `last()`) and `noState` (no
`value`/`checked`/`disabled`, no `is-*`/`active` classes). Free text (aria-label, placeholder, label, visible text) is checked only against
generated-hash patterns, so digits in text do not reject a candidate; the `note` then says that the text contains digits and may be dynamic.
When nothing passes, `"lacked": true` with no candidates: the verb never guesses.

```
{"ref":"n4","domain":"web","candidates":[{"kind":"css","value":"input[aria-label='Search users']","shadowPath":["app-shell","[data-testid='card-1']"],
 "stability":"stable","signal":"aria-label","checks":{"unique":true,"matches":1,"onTarget":true,"nonVolatile":true,"nonPositional":true,"noState":true}}],
 "lacked":false,"rejected":1,"note":"1 other candidate(s) failed a check."}
```

For an element inside an open shadow root, candidates are CSS relative to the innermost root and `shadowPath` lists the host selectors
(outermost first, each unique inside its own root, verified live: `#id`, else `[data-testid=…]`, else the tag). The element verbs (`click`,
`type-text`, `clear`, `select`, `get-text`, `get-attribute`, `is-visible`, `is-enabled`, `wait-for-element`) take
`--shadow-path '<json array of host css>'` and resolve `FindElement(host₀) → GetShadowRoot() → FindElement(host₁) … → FindElement(locator)`.
Only CSS locators work inside a shadow root; closed roots are out of scope.

### The locator specialist

Agents do not call `locator` from the main conversation: the domain's locator-specialist subagent does, and returns the same small
JSON for web, desktop and mobile: `{ "ref"?, "domain", "candidates": [{ "kind", "value", "shadowPath"?, "stability", "signal" }],
"lacked", "note"? }` (at most 3 candidates, about 700 characters). Its web flow: `find --max 5` on the saved snapshot, pick one
ref, `locator --ref`, map the reply (dropping `checks`), drop any value listed in the request's `rejected`. `lacked: true` is
returned as it is, with one retry using `snapshot --include-brittle` and `locator --allow-brittle` only when the request says brittle
is acceptable; `snapshot_stale` triggers one fresh snapshot, and the other error codes become `lacked: true` with the code in the note.
The main agent writes `candidates[0]` into code, re-delegates with `rejected` after a live miss, and asks the user when `lacked`.

## Desktop (UIA)

`bellatrix desktop snapshot`, `find` and `locator --ref` follow the same contract as web: the same pair of files, refs in
document order, the size guard, `--keep`, `find --max` with `total` / `truncated`, and the same `locator` reply. What differs is the
source and the keys. Code: `src/Bellatrix.Execution/Snapshots/Desktop/`.

**Source.** One `PageSource` XML from the driver (WinAppDriver or NovaWindows), no per-element calls. `DesktopPageSourceParser`
turns every element into a raw record (the same `RawElementRecord` as web): the tag is the UIA ControlType with its casing kept
(driver XPath is case-sensitive), `parent` the nearest element ancestor, `visible` is `IsOffscreen != "True"`, and the attributes
kept are the non-empty `AutomationId`, `Name`, `ClassName` and `RuntimeId`. `DesktopLinesFormatter` and `DesktopVolatilityRules`
(plain C#) turn the records into lines.

```
<ref> <ControlType> AutomationId=<id> Name=<name> ClassName=<class>
```

- **keys**, in this order, each only when present: `AutomationId` (not generated), `Name` (whitespace collapsed, cut at 80 with
  `...`, quoted when it has a space, `"` or `\`), `ClassName` (not generated, and not printed when it only repeats the ControlType).
  There are no `{text}` braces: the `Name` is the accessible text.
- **kept** when the element is visible and has a printed `AutomationId` or `Name`, or its ControlType is interactive (`Button`,
  `Edit`, `CheckBox`, `ComboBox`, `RadioButton`, `Hyperlink`, `MenuItem`, `ListItem`, `TabItem`, `Slider`, `Spinner`, `SplitButton`,
  `Tab`), so a nameless `Edit` still gets a line. A container with nothing to print is dropped from the lines but stays in
  `.records.json` (it can anchor a scoped XPath).
- **never printed**: `RuntimeId` (kept in the records only, to check that a locator found the same element), `IsEnabled`,
  `IsOffscreen`, `IsSelected`, `ToggleState`, `Value`, `HasKeyboardFocus`, geometry. State belongs to assertions.
- `--include-brittle`: an interactive element whose only handle is a generated `AutomationId` or `ClassName` is printed with
  `~AutomationId=<token>` / `~ClassName=<token>`, so `locator --allow-brittle` can reach it.
- `.records.json` has `"domain": "desktop"` and `"window"` (the window title at capture) where web has `url`. A web pair given to a
  desktop verb, or the other way round, fails with `snapshot_not_found`; so does an old desktop `.json` snapshot.

```
n11 Text AutomationId=CalculatorResults Name="Display is 0" ClassName=TextBlock
n32 Button AutomationId=equalButton Name=Equals
n20 Edit
```

**Generated tokens** (`DesktopVolatilityRules`, named rules like web's): an `AutomationId` that is a GUID, a long hexadecimal
handle, a number of 65536 or more (a window handle: WinForms controls without a name get one, new on every launch; resource ids such as 15 or 1001 stay), or a name ending in a counter (`row_12871`); a `ClassName` that carries a WinForms hash
(`WindowsForms10.EDIT.app.0.141b42a_r6_ad1`), an `HwndWrapper[…]` instance name, a GUID or a hexadecimal suffix. `Name` is never
stripped, since it is the visible text.

**Locator** (`desktop locator --ref <nK> [--snapshot <path>] [--allow-brittle]`). Desktop element verbs take XPath only, so every
candidate has `"kind": "xpath"` and no `shadowPath`. Ladder, best first (a rung that does not apply is skipped):
`//*[@AutomationId='x']` (`automation-id`); `//Button[@Name='x']` (`name`, with the ControlType); `//Edit[@ClassName='x']` (`class`);
then an XPath scoped under the nearest ancestor with a stable `AutomationId`
(`//Pane[@AutomationId='P']//Button[@Name='x']`, or `//Pane[@AutomationId='P']//Edit` with signal `control-type` when the element has
nothing of its own). With `--allow-brittle` a locator built on a generated token is appended last, marked `"stability":"brittle"`.
The checks are web's: `unique` (the driver finds exactly one element), `onTarget` (the match is the snapshot's element: same
`RuntimeId`, or same `AutomationId`, `Name` and `ClassName` when the driver reports none), `nonVolatile`, `nonPositional`, `noState`.
`snapshot_stale` means the window title is no longer the one in the records. When nothing passes: `"lacked": true`, never a guess.

**Limit: dynamic names.** A `Name` can hold a value that changes while the app runs (a display, a counter, a status line). It is
printed like any label, because a pattern cannot tell it from fixed text. The locator therefore leads with an `AutomationId` whenever
the element has one, and notes a `Name` that contains digits. An element whose only handle is such a `Name` can get a locator that
matches the window as it was at snapshot time and not later; nothing detects that.

## Intentionally excluded

- `value`, `checked`, `disabled`, `selected`, textarea content: state belongs to assertions, not to locators, and it changes on every interaction.
- Generated ids and classes: decoys; the next build breaks any selector built on them.
- Abbreviated keys (`tid=`, `lbl=`): they get echoed into selectors by the model.
- `textContent` of non-interactive elements: it repeats the leaves' text on every ancestor. CSS-rendered text (`innerText`) is never used.
- A select's option list as text: the options are lines of their own.
- Closed shadow roots and cross-origin iframes: not reachable from page script, so their content is absent.
- Per-element `style`, geometry and element position: not a stable signal.

## Known limits

Desktop lines carry no ancestor or container context: two dialogs that hold identical buttons are told apart only by the request's
`near` / `containerRef` hints and by the scoped XPath rung.

`textContent` includes text that CSS hides inside an interactive element (a visually hidden `span`). Whether a ref can be resolved
back to an element is not part of this format.
