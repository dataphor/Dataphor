description: The list of changes existing applications will notice now has a column saying what words to search an application for, with two small tools that build and guard it, and the one short section filled in as the worked example.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, tools/docs-migration-notes/check_notes.py, tools/docs-migration-notes/look_for_candidates.py, tools/docs-migration-notes/test_check_notes.py, tools/docs-migration-notes/README.md, tools/docs-migration-notes/pages.tsv, tools/docs-size-check/README.md, AGENTS.md, docs/contributing/writing-docs.md, docs/modernization-plan.md, tickets/rules/10-dataphor.md, tickets/backlog/debt-tool-tests-not-run-by-ci.md
----
## What landed

`docs/migration-notes.md` is the running record of every change an existing application, a deployment script or a custom C# extension can notice in the move from 3.1 to 4.0. Finding the entries that touch one particular application meant reading all 243 of them. Every entry now has a third cell, `Look for`, naming the literal strings an application would contain if the change affects it, so that check becomes a `grep` of the application's D4, its form documents and its extension source.

Landed by `ticket(implement): debt-migration-notes-look-for-column`:

- **Two rows of the record were rendering with extra columns**, a live defect: three pipe characters sat unescaped inside code spans (`` `--logging on|off` ``, `` `\o text|json` ``, `` `echo select 1; | dataphor d4 repl` ``), and GitHub splits a table row on its pipes before it parses inline markup. They are written `\|` now and read exactly as before.
- **All five tables are `| Status | Change | Look for | What to do |`** — 243 data rows, inserted by script after the second-to-last unescaped pipe. Verified in review: every pre-existing cell is byte-identical except the two escape fixes above.
- **`tools/docs-migration-notes/`**, standard-library Python 3 in the shape of `tools/docs-size-check/`: `check_notes.py` (the invariant checker — cell counts against each table's own header, bare pipes in code spans, the page assignment, the per-page word totals), `look_for_candidates.py` (prints each entry's backtick-quoted tokens, so filling a cell is curation rather than a hunt), `pages.tsv` (which page each filled entry moves to when the split lands), `README.md` and `test_check_notes.py`.
- **The eleven entries of `## Building from source` are filled** as the worked example; the other 232 cells are empty, which is how tickets 51–56 find their work.
- **The append rule states the cell** in `AGENTS.md`, `docs/contributing/writing-docs.md`, `tickets/rules/10-dataphor.md` and — a fourth place the ticket had not named — the record's own "How to maintain it" paragraph, which is the instruction a landing agent actually reads.
- Three stale word counts in `tools/docs-size-check/README.md`'s "deliberately outside the set" table were re-measured, as were the two figures in its `NOTE:` naming the architecture pages nearest the limit (~1,025 and ~985 claimed; 1,451 and 1,453 measured).

## Review findings

Read the implement diff before the handoff summary. Checked: the escape fix (reconstructed every new row without its third cell and compared byte-for-byte against `HEAD~1` — only the two intended rows differ); the eleven filled cells against their entries' prose; all fourteen declared pages against the eleven assignments; `check_notes.py` against its own README claim by claim; both tools' error paths; every document that states the append rule or quotes a word count.

**Fixed in this pass (minor).**

- **The page word totals understated every entry by five words**, the row's own pipes. `check_size.py` counts `wc -w`, to which the pipes of `| a | b |` are words; `Entry.words` counted the cells alone. That is the number that predicts whether the split's pages clear the 4,000-word gate, so it has to agree with the gate: `building-from-source.md` reads 1,509 now, which is exactly `prose_words` of those eleven lines, where it read 1,454. Measured both ways; the README sentence claiming the two tools agree is now true.
- **A mistyped `--section` reported nothing and exited 0**, which reads exactly like a section with no work left — and `--section` is how tickets 51–56 see their own work. A name matching no `##` heading is now an error that lists the headings the record has.
- **Two entries whose `Change` text is identical hash alike**, so one `pages.tsv` line answered for both and the second entry's missing page assignment went unreported — the one way an entry can silently lose its page. Reported as `duplicate` now. No such pair exists in the record today; a copy-pasted entry is exactly what the checker is for.
- **A missing file was reported as "cannot read as UTF-8"** by both tools, which sends a reader after the wrong problem. They say `no such file` now.
- `section_names` existed in both tools; `look_for_candidates.py` imports `check_notes`' copy. The `check()` docstring claimed the page-assignment checks always cover the whole record, where `unkeyed` is narrowed by `--section` like the other per-entry findings; corrected.
- **`docs/modernization-plan.md`'s ticket-cutting rule was a fifth restatement of the append rule** still saying only "appends an entry" — the same class of defect the implementer found in the record's own maintenance paragraph. It names the cell now. Re-measured the plan afterwards (70,668 words) and updated the figure `tools/docs-size-check/README.md` quotes, since that table's whole point is that it is measured and dated.

**Tests.** Three cases added, each the reproduction of a finding above: the entry word count against `wc -w` of its line, the unknown-section error, and the duplicate-`Change` report. No test added for `page_is_declared`'s child-page branch — it was exercised by hand and a wrong `page` value is a loud error, not a silent one. None of the implementer's four cases was cut: each pins a branch that can go wrong quietly (the escape rule, the bare pipe, an edited entry, a stray assignment).

**Tripwires recorded at their sites, not filed.** Two `NOTE:` comments in `check_notes.py`: `parse` reads one table per `##` section, so a section that ever grew a *second* table would read that table's header as an entry (with the fix to make if it happens); and a pipe preceded by an escaped backslash reads as escaped in `bare_pipes_in_code` and as a cell boundary in `split_cells` — no row contains that pair, and the disagreement would surface as a loud cell-count error rather than silently. The implementer's own `NOTE:` in `split_cells` (an empty field at either *end* of a row is dropped as a border pipe, which is why `Look for` must stay interior) was checked and left.

**No tickets filed, and no finding deferred.** Every finding above was a minor one fixable in this pass. The two judgement calls the handoff asked a reviewer to check were both confirmed: an entry with an empty cell is correctly `pending` rather than an error (the ticket's literal reading would have had ticket 51 start on a red checker), and `over` and `form` are correctly reported rather than failed. The CI gap — neither `check_notes.py` nor its tests runs in `.github/workflows/docs.yml` — is already an arm on `tickets/backlog/debt-tool-tests-not-run-by-ci.md`; no second ticket. `check_notes.py` at 514 lines (`wc -l`) is in line with its siblings (`check_links.py` 545, `coverage_report.py` 749), so no size-debt finding. The eleven filled cells read as terms an application's author would have written; two have a genuine second arm (the docking-library entry also changes a public member an extension uses, the syntax-highlighting entry also matters to an installer's file list) and stay on one page by the one-entry-one-page rule.

**Not checked by eye.** Rendering was verified structurally — every data row splits into four cells against its table's own header and no row has a bare pipe in a code span, which is what a renderer acts on — but no page was opened in a browser.

## Validation

Every command run in the review pass, with its result:

```
python tools/docs-migration-notes/check_notes.py                     # 243 entries, 11 filled, 232 to fill, 0 errors
python tools/docs-migration-notes/check_notes.py --section "Building from source"   # 0 errors
python tools/docs-migration-notes/check_notes.py --section "nope"    # exit 1, names the five headings
python -m unittest discover -s tools/docs-migration-notes            # 7 tests, OK
python tools/docs-migration-notes/look_for_candidates.py             # the five sections, 232 left
python tools/docs-link-check/check_links.py docs                     # 3876 links, 0 errors
python tools/docs-link-check/check_links.py tools                    # 9 links, 0 errors
python -m unittest discover -s tools/docs-link-check                 # 14 tests, OK
python tools/docs-size-check/check_size.py                           # 23 files, 0 over the limit
python -m unittest discover -s tools/docs-size-check                 # 7 tests, OK
```

**No .NET build or test was run, deliberately: the whole ticket's diff holds no compiled file.** `git diff --name-only HEAD~1` plus the review's own changes is six Markdown files, four Python files and one TSV; a build could not tell this change anything, and CI builds the solution in both configurations on the push regardless.

## Known gaps, carried forward

- **232 of 243 cells are empty**, by design: tickets 51–56 fill them section by section, and `debt-split-the-migration-notes` turns an empty cell into an error once they are done.
- **Only one of the fourteen declared pages has entries** (`building-from-source.md`, 11 entries, 1,509 of 4,000 words). Whether the taxonomy holds is not yet tested by use; the first real test is ticket 51, whose 36 entries are expected to spread across four pages.
- **The record's word count moved**, 39,616 → 40,011, because the column is words. Tickets 51–57 quote the pre-change total and per-section counts; their *entry* counts — the figures that scope the work — are unchanged, so no downstream ticket was edited.
- **`pages.tsv` and the tool's files are LF in the working copy** where the record is CRLF. The index is LF for every one of them, the same as `tools/docs-size-check/`, so a clone is unaffected and both tools read either.
