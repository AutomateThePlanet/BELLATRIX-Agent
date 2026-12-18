---
name: bellatrix-project-scaffolding
description: Skill for setting up and maintaining the BELLATRIX scaffolding of this repository - when to run bellatrix init, init --adopt, add-domain and verify, and why the bellatrix-* skills, subagents and .bellatrix files are never written or edited by hand.
---

# BELLATRIX scaffolding: use the CLI, not your hands

The BELLATRIX skills, subagents, the instruction fragment and the manifests in `.bellatrix/` are **generated** by the `bellatrix` CLI. It records a hash of every file it writes, skips files the user edited, and never overwrites a file it did not write. Hand-written copies break all three guarantees, so:

- **Never create or edit by hand:** anything named `bellatrix-*` in your agent's skills or agents folders, `.bellatrix/bellatrix.instructions.md`, `.bellatrix/manifest.*.json`, or the one BELLATRIX line or block in your agent's instructions file. `bellatrix verify` reports a hand-written `bellatrix-*` entry as a problem.
- `.bellatrix/config.json` belongs to the user: change only what the user confirmed, then run `bellatrix config validate --json`.
- If a skill, agent or fragment looks wrong or outdated, tell the user and run the command below. Do not patch the file.

Every command prints JSON; always pass `--json`. Preview first with `--dry-run`: the `plan` list names every path with its action and the reason, and nothing is written.

## Which command

| Situation | Run |
|---|---|
| A new repository without BELLATRIX scaffolding | `bellatrix init --dry-run --json`, then `bellatrix init --json` |
| A repository that already has a BELLATRIX test project | `bellatrix init --adopt --dry-run --json`, then `bellatrix init --adopt --json` |
| One more domain (desktop, web, mobile or api) for an initialized repository | `bellatrix add-domain <domain> --dry-run --json`, then `bellatrix add-domain <domain> --json` |
| Is the scaffolding still consistent? (after a pull, an upgrade, or before relying on a skill) | `bellatrix verify --json` |

`--agent <a,b>` limits a command to some AI agents (`add-domain` and `verify` default to every agent that was scaffolded). `--domains <d,d>` limits `init`. Adopting never moves or rewrites the test project's code.

## Read the result, then act

- **`init` exits 3, `add-domain` reports `conflict`:** files already exist at scaffold paths and no manifest records them (`conflicts`). Stop, list the paths for the user and let them decide. Never delete, rename or overwrite those files yourself. `bellatrix init --regenerate` overwrites them (and files the user edited) and lists every overwritten path in `overwritten`: run it only when the user says so.
- **`init --adopt` exits 2 (`adopt_refused`):** no BELLATRIX test project, no supported test framework, or several languages. Report the message to the user; do not scaffold by hand instead.
- **`add-domain api` exits 2 for a TypeScript project:** BELLATRIX TypeScript has no API module. Nothing is written.
- **`verify` exits 1:** read `problems` in the error details. A missing file or an outdated template is fixed by `bellatrix init`; a domain that is configured but not installed by `bellatrix add-domain <domain>`; a hand-written `bellatrix-*` entry is for the user to delete or rename. `verify` never changes anything.
- **`verify` warnings (exit 0):** `modified` files are the user's edits and stay; a framework that `differs` from or is `unknown` against the version the skills were written for is worth telling the user about, not a reason to edit a skill. `bellatrix verify --strict` fails on warnings too.

After any of these, tell the user which files were created, updated or skipped (the `plan`), and that `.bellatrix/` and the generated folders are meant to be committed.
