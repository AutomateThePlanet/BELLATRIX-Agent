---
name: bellatrix-web-components
description: Reference skill for BELLATRIX web component types, the HTML element to component mapping, component methods and properties, and creation patterns.
---

# BELLATRIX Web Components Reference

> **Project settings:** run `bellatrix config validate --json` and read `.bellatrix/config.json` before anything else.
> `{project.*}` below are the values of `domains.web.project` there (`{project.dir}` = the folder of
> `{project.path}`; `{project.rootPath}` = `{project.rootNamespace}` with `/` instead of `.`), and `{testCasesDir}` is
> `domains.web.testCasesDir`, else `testCasesDir`. If the file is missing or invalid, or has no web project,
> **stop and ask the user**, record the answer there and validate again. Never guess a project name or path.

A BELLATRIX web component is a typed wrapper around one HTML element. The component type decides which actions and validations are available, so pick it from the element's tag, `type`, and ARIA role as recorded during scenario execution — never guess it.

{{> lang:catalog}}
## Driving the Same Controls Live with the CLI

During scenario execution (`bellatrix-web-execute-scenario`) the same controls are exercised with `bellatrix web` verbs. Map each intent to the verb that matches the control:

| Intent | CLI verb | Notes |
|--------|----------|-------|
| Click a button / link / tab / checkbox / radio | `click --locator <s>` | Toggles a checkbox |
| Enter text | `type-text --locator <s> --text "…"` | Clears the field first, then types |
| Clear a field | `clear --locator <s>` | |
| Choose a `<select>` option | `select --locator <s> --value "<visible text>"` | `--value` is the option's visible text |
| Read text | `get-text --locator <s>` | The element's visible text |
| Read an attribute / property | `get-attribute --locator <s> --attribute <name>` | e.g. `value`, `checked`, `href`, `disabled`, `aria-expanded` |
| Visibility / enabled state | `is-visible` / `is-enabled` | |
| Wait until present | `wait-for-element --locator <s> [--timeout-ms N]` | Check `found` in the response |

All element verbs accept `--strategy css|xpath|id|class|name|tag|linktext|partiallinktext` (CSS by default; XPath auto-detected when the locator starts with `/` or `(/`).

### Reading the Element Type from a Snapshot

Each snapshot line starts with the element's tag (lowercase) and prints `type=` (inputs and buttons) and `role=` when present — use them to choose the component:

| Snapshot line | Means |
|---------------|-------|
| `input type=password …` | Password field |
| `input type=checkbox …` | Checkbox |
| `div role=button …` | Clickable non-button element — type it as a clickable component |
| `a href=… {…}` | Link |
| `select …` | Native dropdown — the CLI `select` verb works; a custom dropdown needs click + re-snapshot + click |

`--interactive-only` keeps links, buttons, inputs, selects, options, textareas, labels, summaries and elements with an interactive ARIA role.

Always resolve a locator from a fresh snapshot, interact, and re-snapshot after the DOM changes. Prefer `data-testid`; fall back per the ladder in `bellatrix-web-locators-and-waits`.

{{> lang:creating}}
