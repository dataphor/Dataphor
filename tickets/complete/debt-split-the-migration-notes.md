description: The long list of changes existing applications will notice is now an index plus one page per kind of thing an application contains, and a word-count check keeps it that way.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, docs/migration-notes/, tools/docs-migration-notes/split_record.py, tools/docs-migration-notes/check_notes.py, tools/docs-migration-notes/test_check_notes.py, tools/docs-migration-notes/look_for_candidates.py, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, tools/docs-size-check/check_size.py, tools/docs-size-check/test_check_size.py, tools/docs-size-check/README.md, docs/README.md, docs/contributing/writing-docs.md, docs/contributing/running-the-samples.md, docs/modernization-plan.md, AGENTS.md, tickets/rules/10-dataphor.md, .github/workflows/docs.yml
----
## What landed

`docs/migration-notes.md` was a single 41,215-word file holding 243 entries under five headings. It is now a 747-word index, and the entries are on 18 pages under `docs/migration-notes/` — 14 named for a kind of thing an application contains, plus 4 children where a page outgrew the word limit. The pages, the index, the word-count gate and four statements of the "add an entry in the same commit" rule landed together in `ticket(implement): debt-split-the-migration-notes`, because a gate added before the pages exist turns the documentation workflow red, and a rule still naming the old single file sends the next landing ticket to a page that no longer holds entries.

| Page | Words | Entries |
|---|---|---|
| `migration-notes.md` (the index) | 747 | 0 |
| `d4-language.md` | 3,597 | 17 |
| `d4-language/printed-and-scripted-d4.md` | 1,782 | 7 |
| `d4-language/defaults-checks-and-handlers.md` | 1,891 | 6 |
| `d4-transactions.md` | 2,954 | 16 |
| `d4-values.md` | 1,461 | 6 |
| `catalog-and-libraries.md` | 2,466 | 12 |
| `devices-and-connections.md` | 1,723 | 9 |
| `forms-and-the-windows-client.md` | 2,409 | 13 |
| `extensions-engine.md` | 1,454 | 11 |
| `extensions-engine/value-ownership.md` | 2,946 | 11 |
| `extensions-catalog.md` | 2,548 | 14 |
| `extensions-client-and-protocol.md` | 2,729 | 19 |
| `extensions-client-and-protocol/client-and-provider.md` | 2,526 | 17 |
| `extensions-user-interface.md` | 3,565 | 26 |
| `extensions-platform.md` | 1,063 | 15 |
| `deployment-and-hosting.md` | 2,977 | 26 |
| `command-line-tools.md` | 2,232 | 7 |
| `building-from-source.md` | 1,552 | 11 |

Supporting changes:

- **The word-count gate holds one checked set per limit.** `CHECKED` in `tools/docs-size-check/check_size.py` is a tuple of `CheckedSet(name, limit, patterns)`: architecture pages at 1,500, migration notes at 4,000. Each over-the-limit finding names which limit it was measured against, `--limit N` overrides every set, and a page matched by two sets is measured once.
- **The record's own checker reads the pages instead of the file.** `check_notes.py` now reads the index and every page found on disk. An empty `Look for` cell became an error (the back-fill is finished). Three checks are new: a table row on the index, and a page that neither the index nor `docs/README.md` links — the one failure the link check cannot see, since it reports a link pointing at nothing and never a file nothing points at. `--section`, the `section` finding and all word counting are gone; `check_size.py` measures the real files now.
- **`pages.tsv` lost its `section` column** (`page`, `key`, `first_words`) and the `page` column is checked against where each entry actually is.
- **`split_record.py` did the move and is kept so it can be re-run.** It reads the record and `pages.tsv` at a revision, applies the split, and proves that the multiset of rows it writes equals the multiset of the record's rows transformed. It refuses to write if any of its 13 named cross-reference rewrites fails to match exactly once or lands on an unexpected page.
- **24 of the 243 rows had their text changed; 219 moved byte for byte.** 13 carried a relative link written from `docs/`, repointed for the page's depth; 12 held a cross-reference the split breaks (13 references, one row having two). A positional reference whose target lands on the *same* page was left alone, because the split preserves record order within a page.
- **The append rule was restated in four places** — `AGENTS.md`, `docs/contributing/writing-docs.md`, `tickets/rules/10-dataphor.md` and the index's own maintenance section — and two specific citations were repointed (`docs/contributing/running-the-samples.md`, and a dead `#custom-c-extensions` anchor in `docs/modernization-plan.md`).
- **The accepted-tradeoff note for the 28 generic source citations is on the index**, since that decision has no single code site.

## Review findings

### Verified first, before reading the handoff

**The move itself is proved, not asserted, and I re-proved it independently.** Regenerating all 18 pages from the pre-split commit (`split_record.py --revision <split>^ --out <dir>`) and diffing against what landed gives an **empty diff**, for the pages and for `pages.tsv`. Nothing was lost or silently reworded.

**All 13 cross-reference rewrites point at a target that exists on the page named.** Checked by hand: the `Alphora.Dataphor.DAE.REST` removal is on `extensions-engine.md:17`; the table-assignment entry is on `d4-values.md:9`; the `System` library's 4.0.0.0 version is on `catalog-and-libraries.md:16`; error 130103 is on `d4-language.md`; the two secured-connection targets are on `deployment-and-hosting.md:22` and `client-and-provider.md:9,11`; `UseServiceConfiguration` is on `deployment-and-hosting.md:12`, above the row citing it; `IfNil` is on `value-ownership.md:17`, above the row citing it.

**The judgment call the handoff flagged holds up.** All 13 remaining positional references ("the entry below", "the entry above", "the row below") resolve on their own page in the stated direction — including the `` `DBFile` entry above`` on `extensions-user-interface.md:26`, which has four `DBFile` entries above it on that same page (21–24, and 24 is the matching "subclass declared in another assembly can be constructed" entry). Narrowing the ticket's "decide one way for all of them" to "rewrite what the split breaks" was correct; rewriting the rest would have made a move into a rewrite. No defect.

**Every quoted number re-measured and exact.** Index 747; `d4-language.md` 3,597; `extensions-user-interface.md` 3,565; `modernization-plan.md` 70,668; `perf-baseline.md` 3,565; `coverage-report.md` 3,567; `hosting-protocol-discovery.md` 1,453; `catalog-and-store.md` 1,451. The `nothing literal` figures agree too (16 cells, 18 occurrences counting the index's two prose mentions).

**No stale anchor anywhere.** A repository-wide grep for `migration-notes.md#` finds no hit in any tracked file — only in run logs and the ticket's own prose. The 28 generic citations under `src/` and `tests/` name no page or section and land correctly on the index.

**Source hygiene.** Every page and `pages.tsv` is UTF-8 with no byte-order mark and CRLF, matching the record it came from. My own edits preserved each file's existing terminators and byte-order-mark state (the `git diff` LF→CRLF warning on the two Python-tool files is the pre-existing `core.autocrlf` one, already noted in the handoff, and predates this stage).

### Found and fixed in this pass (5, all minor)

1. **A documented command that cannot work any more.** `tools/docs-migration-notes/README.md` offered `split_record.py --dry-run` in its "Run them" block and said `--revision` defaults to `HEAD`. At `HEAD` it exits 1 (`pages.tsv:2: 3 fields, expected 4`), because the split retired the column it reads — so the only re-verification recipe the record has was broken by the very commit that documented it. Fixed on both sides: `--revision` is now **required** (there is no revision at or after the split it can read, so a default is a trap), the field-count error names the likely cause and the remedy, and the README's "Re-verifying the split" section carries a recipe that runs — including the `git log --grep` that survives a rebase. Verified end-to-end: the no-argument form gives a usage error, `--revision HEAD` gives the diagnostic, and the documented recipe produces the empty diff above.
2. **A fifth statement of the append rule, missed.** `docs/modernization-plan.md` — this ticket's own anchor document — told every ticket to append "an entry to `docs/migration-notes.md` in the same commit", which is exactly the instruction the ticket set out to retire in the other four places. Repointed at the page for the kind of thing changed, naming the index.
3. **`tools/docs-migration-notes/README.md` findings table described the old shapes.** `malformed` said "not four tab-separated fields" (`pages.tsv` is three columns now), and `unreadable` said "the record or `pages.tsv`" (it covers the index, `docs/README.md`, any page and `pages.tsv`). Both corrected.
4. **The README's cross-check snippet printed a bare line number.** `print(e.line, absent)` identified a row while the record was one file; across 18 pages it names nothing. Now prints `page:line`. The snippet runs: 243 entries, 48 rows with a term absent from their own row, matching what the surrounding prose says to expect.
5. **"Each takes `--root DIR`" was over-broad** once `split_record.py` joined that run block — it takes neither `--root` nor a record on disk. Scoped to the two checkers, with `split_record.py`'s own `--revision`/`--out` and its `git` dependency named.

### Major findings: none

Nothing met the filing bar, and the reason is specific rather than "looks good": the two things that could have been class-level defects are already closed by construction. A row lost, duplicated or reworded in the move is caught by `split_record.py`'s multiset proof, which refuses to write rather than guessing — rung 2 of the ladder, already built. An entry quietly moved, dropped or edited **after** the split is caught by `pages.tsv`'s hash key plus the new `page`-column check, which reports it by name — also already built, and it earned its keep mid-implementation when the first split wrote keys from pre-transform text and the checker named all 17 affected rows. The remaining five findings are each a single wrong sentence or flag at one site, with no class behind them, so they were fixed here rather than filed.

### Tripwires parked

- **A parent page does not link its own children.** `d4-language.md`, `extensions-engine.md` and `extensions-client-and-protocol.md` each have children, and the nesting lives on the two indexes only; a reader arriving at a parent from a cross-page link sees just the back-link to the index. Fine while a parent has one or two children and readers arrive from an index, and adding the lists now would cost the empty re-verification diff for no reader the back-link does not already serve. Parked as a `NOTE:` in the "A second level appears only where measurement needs one" paragraph of `tools/docs-migration-notes/README.md`, with the condition that trips it.
- **The two fullest pages are the ones that split next**, within about 450 words of the 4,000 cap and growing with every landing entry. Already parked by the implementer as a `NOTE:` in `tools/docs-size-check/README.md`, re-measured and still accurate; nothing added.

### Considered and left as landed

- **The accepted-tradeoff note on the index stands.** Its revisit condition ("a reader reports being unable to find the entry such a citation meant") has not tripped. That includes the two comments in `tests/DAE.Server.Tests/ReferenceSignatureGoldenTest.cs` which state the append rule rather than merely cite the record: the index's own maintenance section tells a developer landing there where the entry goes, so repointing engine and test source is still a large diff for no reader's benefit.
- **`pages.tsv` keeps its place.** The handoff offered retiring it. It is the only thing that makes an edit to a landed entry's text, or an entry moved between pages, a *reported* error rather than a diff nobody reads — for an append-only record that is worth one line and one copied hash per future entry.
- **`split_record.py` stays in `tools/`.** Now that its documented recipe actually runs, keeping it is what makes the move checkable by the next person instead of trusted; `look_for_candidates.py` is the precedent.
- **The index's 747 words against the ticket's "a few hundred"** is the 18 page bullets carrying the scope descriptions a reader picks pages with. Trimming them is the only way down and would cost the thing the index exists for.

### Tests

**None added, and none owed.** The implementer's four new cases were reviewed as code and all kept — each pins a behaviour that changed in this commit (per-set limits and the limit naming; `--limit` as a whole-gate what-if; the `Look for` cell becoming an error; page reachability from both indexes; the `page` column's invariant), none restates the implementation or verifies a mock, and the two deletions were right: `Entry.words` no longer exists and `--section` is gone, so those tests had no subject. My own five fixes are prose and argparse wiring — the `--revision` change is exactly what `argparse` already enforces, and its diagnostic is an error string, so a test for either would be testing wiring.

### What was run

The diff touches no C# or D4 file, so the "one ring wider" rule resolves to the Python tool suites plus all three documentation gates. All clean after the fixes:

```
python tools/docs-migration-notes/check_notes.py        243 entries on 18 pages, 0 errors
python tools/docs-size-check/check_size.py              architecture pages: 23 files, limit 1500
                                                        migration notes: 19 files, limit 4000
                                                        42 files checked, 0 over the limit, 0 excepted
python tools/docs-link-check/check_links.py docs        539 files, 3943 links, 0 errors, 0 pending, 17 external
python -m unittest discover -s tools/docs-migration-notes    OK (9)
python -m unittest discover -s tools/docs-size-check         OK (9)
python tools/docs-migration-notes/split_record.py --revision <split>^ --out <dir>
                                                        verified: 243 rows in, 243 rows out, multisets equal;
                                                        diff against docs/migration-notes/ empty
dotnet build Dataphor.slnx                              0 errors, 204 pre-existing warnings
```

Built because the project's rule says to build first; the warning count matches the implement stage exactly, and no compiled file is in the diff. No pre-existing test failure surfaced, so nothing was written to `tickets/.pre-existing-error.md`. No log or artifact was left in the tree.
