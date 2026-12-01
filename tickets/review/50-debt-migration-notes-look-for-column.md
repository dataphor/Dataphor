description: The list of changes existing applications will notice now has a column saying what words to search an application for, with two small tools that build and guard it, and the one short section filled in as the worked example.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/check_notes.py, tools/docs-migration-notes/look_for_candidates.py, tools/docs-migration-notes/test_check_notes.py, tools/docs-migration-notes/README.md, tools/docs-migration-notes/pages.tsv, tools/docs-size-check/README.md, AGENTS.md, docs/contributing/writing-docs.md, tickets/rules/10-dataphor.md, tickets/backlog/debt-tool-tests-not-run-by-ci.md
difficulty: medium
----
## What landed

`docs/migration-notes.md` is the running record of every change an existing application, a deployment script or a custom C# extension can notice in the move from 3.1 to 4.0. It was 243 entries that a reader had to read in full to find the ones touching their application. Each entry now has a slot saying what to search an application for, so that check becomes a `grep`.

**Phase 1 — the record was not safe to edit by script.** Three pipe characters sat unescaped inside code spans of two rows (`` `--logging on|off` `` in the `dataphor server` entry, `` `\o text|json` `` and `` `echo select 1; | dataphor d4 repl` `` in the `dataphor d4 repl` entry). GitHub splits a table row on its pipes before it parses inline markup, so **those two rows were rendering with extra columns** — a live defect, and one that would have made any column-editing script insert the new cell inside the wrong cell. They are now written `\|`, which the table parser puts back inside the span: both rows read exactly as before (verified by splitting the row on unescaped pipes and unescaping each cell: the spans come back as `--logging on|off`, `\o text|json` and `echo select 1; | dataphor d4 repl`).

**Phase 2 — `tools/docs-migration-notes/`**, standard-library Python 3, in the shape of `tools/docs-size-check/`:

- `check_notes.py` — the invariant checker. Cell counts against each table's own header (counting **unescaped** pipes only), bare pipes inside code spans, the page assignment in `pages.tsv` against the record, declared pages, and the per-page word totals. Exits 1 on anything that would silently break the record.
- `look_for_candidates.py` — prints a section's entries with their backtick-quoted tokens, so filling the cells is curation rather than a hunt through prose. Read-only.
- `README.md` — the cell format, the `nothing literal` form, the fourteen declared pages, the 4,000-word limit and why it is not the architecture set's 1,500, and the whole finding table.
- `test_check_notes.py` — four cases, below.
- `pages.tsv` — eleven lines plus its header.

**Phase 3 — the column.** All five tables are now `| Status | Change | Look for | What to do |`: 243 data rows, 5 header rows and 5 separator rows, inserted by script after the second-to-last unescaped pipe so **every existing cell is byte-identical**. The eleven entries of `## Building from source` are filled and recorded in `pages.tsv`; the other 232 cells are empty, which is how tickets 51–56 find their work.

**Phase 4 — the rule and the stale figures.** The append rule now states the cell in four places, not the three the ticket named (see below). `tools/docs-size-check/README.md`'s "deliberately outside the set" table had three stale counts; all are re-measured.

## How to validate

```
python tools/docs-migration-notes/check_notes.py                  # 243 entries, 11 filled, 232 to fill, 0 errors
python tools/docs-migration-notes/check_notes.py --section "Building from source"
python -m unittest discover -s tools/docs-migration-notes          # 4 tests
python tools/docs-migration-notes/look_for_candidates.py           # the five sections and what is left in each
python tools/docs-migration-notes/look_for_candidates.py building  # the worked example's candidate terms
python tools/docs-link-check/check_links.py docs                   # 3876 links, 0 errors
python tools/docs-size-check/check_size.py                         # 23 files, 0 over the limit
python -m unittest discover -s tools/docs-size-check               # 7 tests, unchanged
```

All of the above were run and are listed with their actual output. **No .NET build or test was run: no file in the diff is compiled or packaged** (`git diff --name-only` is six Markdown files, plus the new tool folder of Python, Markdown and a TSV).

Worth reading by eye rather than by script: the eleven filled cells in `## Building from source` (whether those are the terms an application's author would actually have written), the four rule statements, and the new `README.md`'s reasoning for 4,000 words.

## Judgement calls a reviewer should check

- **"An entry missing from `pages.tsv`" is an error only for an entry whose cell is filled.** The ticket listed that as a flat error; taken literally the tool would exit 1 on 232 entries from the day it lands, and ticket 51 would begin on a red checker. Since one read of an entry decides both its cell and its page, an entry with an empty cell is *expected* to have no assignment: it is reported as `pending` (not an error), and a filled cell with no assignment — a ticket that forgot the page — is the error. This is the one place the implementation reads the ticket rather than following it word for word.

- **A fourth place states the append rule, and the ticket named three.** `docs/migration-notes.md`'s own "How to maintain it" paragraph said *"One line saying what changed, one saying what to do about it"* — the instruction a landing agent actually reads, inside the file it is editing. Updating `AGENTS.md`, `docs/contributing/writing-docs.md` and `tickets/rules/10-dataphor.md` while leaving that one would have left the record telling its next author to write two cells. It now says three and points at the tool.

- **All eleven `Building from source` entries went to `building-from-source.md`.** Each was weighed against the other thirteen pages rather than assumed from its section; the page's declared scope is "the repository layout, the projects and the packages" and every entry in that section is one of those. Two have a genuine second arm, left on one page by the one-entry-one-page rule: the docking-library entry also changes a public member an extension could use (`Alphora.Dataphor.Dataphoria.BaseForm.TabPageContextMenu`), which pulls towards `extensions-user-interface.md`, and the syntax-highlighting entry also matters to an installer's file list. A reviewer who moves either should move the `pages.tsv` line with it.

- **Two findings are reported rather than failed, deliberately.** `over` (a planned page past 4,000 words) stays a report because until the split lands the page is a plan rather than a file, and the fix — a child page — is `debt-split-the-migration-notes`'s to write; the real gate lands with the pages, as the ticket requires. `form` (a filled cell holding neither a backtick nor `nothing literal`) is an addition not in the ticket's list: it catches a cell written as prose, which is the one way a filled cell can be useless, and it is a prompt to look rather than an error because no script can judge whether terms are the *right* terms.

- **The record's word count moved, because the column is words.** It was 39,616 before this ticket and is **40,011** after (243 new cells, the eleven filled ones and the longer maintenance paragraph). `tools/docs-size-check/README.md` and the new `README.md` quote 40,011; the ticket, and tickets 51–57, quote the pre-change 39,616 and the pre-change per-section counts. **Their entry counts — the figures that scope the work — are unchanged**, so no downstream ticket was edited for this.

## Fixed along the way

- **Two more stale figures in `tools/docs-size-check/README.md`.** Its `NOTE:` naming the architecture pages nearest the limit said ~1,025 and ~985 words; re-measured they are 1,451 and 1,453 — each within 50 words of the 1,500 limit, not 475. Same class of defect as the one the ticket exists to correct, in the same file, so it was corrected here: `hosting-protocol-discovery.md` is now the nearest page and the figures carry today's date.
- **One tripwire recorded at its site**, in `split_cells` in `check_notes.py`: the split drops an empty field at either *end* of a row, which is a border pipe. `Look for` is third of four, so an unfilled cell is interior and survives; were the column ever moved to the end, an unfilled row would read as three cells. `NOTE:` at the site.
- **`tickets/backlog/debt-tool-tests-not-run-by-ci.md` gained this tool as an arm** rather than a new ticket: its inventory table was stale in two directions (`tools/docs-convert/` has been deleted with the sources it converted; this folder is new), and the gap now has a second half — `check_notes.py` guards the record's shape and nothing runs *that* either. Neither script nor its tests are in `.github/workflows/docs.yml`; that ticket owns closing it, and the record's own word-count gate arrives with the split.

## Known gaps

- **232 of 243 cells are empty**, by design: tickets 51–56 fill them section by section, and `debt-split-the-migration-notes` turns an empty cell into an error once they are done.
- **Only one of the fourteen declared pages has entries so far** (`building-from-source.md`, 11 entries, 1,454 words against the 4,000 limit). Whether the taxonomy holds up is not yet tested by use — the first real test is ticket 51, whose 36 entries are expected to spread across four pages.
- **Rendering was verified structurally, not visually.** Every data row splits into four cells against its table's own header and no row has a bare pipe in a code span, which is what a renderer acts on; no page was opened in a browser.
- **`pages.tsv` line endings are LF** where the record is CRLF in the working copy. That matches every other text file's state in the index (`core.autocrlf` is true and `.gitattributes` sets no `text` rule), and both tools read either.
