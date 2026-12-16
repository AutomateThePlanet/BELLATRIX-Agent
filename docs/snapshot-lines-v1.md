# Snapshot format "lines v1"

A compact, line-oriented description of a web page for an AI agent that has to choose a locator. One element per line,
a few stable signals per element, no state. It replaces the JSON snapshot that lists every visible element with its
class string and full `innerText`. This page is the specification; the code is
`src/Bellatrix.Execution/Snapshots/Lines/`. The `snapshot` and `find` commands do not use it yet.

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
- **[S:...]** the enclosing shadow hosts' tag names, outermost first, between **literal square brackets**
  (`[S:app-shell>user-card]`). Absent outside shadow DOM.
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

## Intentionally excluded

- `value`, `checked`, `disabled`, `selected`, textarea content: state belongs to assertions, not to locators, and it changes on every interaction.
- Generated ids and classes: decoys; the next build breaks any selector built on them.
- Abbreviated keys (`tid=`, `lbl=`): they get echoed into selectors by the model.
- `textContent` of non-interactive elements: it repeats the leaves' text on every ancestor. CSS-rendered text (`innerText`) is never used.
- A select's option list as text: the options are lines of their own.
- Closed shadow roots and cross-origin iframes: not reachable from page script, so their content is absent.
- Per-element `style`, geometry and element position: not a stable signal.

## Known limits

`textContent` includes text that CSS hides inside an interactive element (a visually hidden `span`). Whether a ref can be resolved
back to an element is not part of this format.
