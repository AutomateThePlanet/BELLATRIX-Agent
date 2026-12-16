# snapshot-lines fixtures

Self-written pages for the "lines v1" snapshot format ([spec](../../../docs/snapshot-lines-v1.md)).

| File | What it is |
|---|---|
| `<name>.html` | the fixture page |
| `<name>.records.json` | the raw records the in-page collector returned for it (recorded from headless Chrome) |
| `<name>.lines.txt`, `no-stable-signal.brittle.lines.txt` | the golden lines the formatter produces from the records |

Unit tests (`SnapshotLinesFixtureTests`) format the recorded records and compare with the goldens; no browser needed.
The browser test (`SnapshotLinesBrowserTests` in `tests/Bellatrix.Cli.E2E`, needs `BELLATRIX_E2E=1` and
`BELLATRIX_E2E_WEB=1`) runs the collector on the pages and compares the formatted result with the same goldens.

To regenerate after an intended change: run the browser test with `BELLATRIX_UPDATE_GOLDEN=1` (re-records
`*.records.json`), then the unit tests with `BELLATRIX_UPDATE_GOLDEN=1` (rewrites the `*.lines.txt`), and review the diff.
