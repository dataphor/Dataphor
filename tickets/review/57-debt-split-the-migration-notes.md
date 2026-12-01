description: Review the split of the long list of changes existing applications will notice into one page per kind of thing an application contains, with the old file now the index and the new pages under a word-count check.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/migration-notes.md, docs/migration-notes/, tools/docs-migration-notes/split_record.py, tools/docs-migration-notes/check_notes.py, tools/docs-migration-notes/test_check_notes.py, tools/docs-migration-notes/look_for_candidates.py, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, tools/docs-size-check/check_size.py, tools/docs-size-check/test_check_size.py, tools/docs-size-check/README.md, docs/README.md, docs/contributing/writing-docs.md, docs/contributing/running-the-samples.md, docs/modernization-plan.md, AGENTS.md, tickets/rules/10-dataphor.md, .github/workflows/docs.yml
difficulty: hard
----
## What landed

`docs/migration-notes.md` was 41,215 words in 243 entries across five `##` sections. It is now a 747-word index, and the 243 entries are on 18 pages under `docs/migration-notes/` - 14 parents named for a kind of thing an application contains, plus the 4 children `pages.tsv` already named. The pages, the index, the word-count gate and the four statements of the append rule land in one commit, because a gate added before the pages exist turns the documentation workflow red and a rule that still says "add an entry to `docs/migration-notes.md`" sends the next landing ticket to a file that is now an index.

**The final page set, measured by the gate itself** (`python tools/docs-size-check/check_size.py --limit 0`), limit 4,000:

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

No page needed a second level beyond the four `pages.tsv` named, so none was created. The two fullest, `d4-language.md` and `extensions-user-interface.md`, are within 450 words of the cap and are the ones that split next.

## Nothing was lost, and it is proved rather than asserted

`tools/docs-migration-notes/split_record.py` did the move and is kept so it can be re-run: it reads the record and `pages.tsv` at a revision (`--revision`, default `HEAD`), applies the split, and compares the **multiset** of rows it writes with the multiset of the record's rows transformed. It refuses to run if any of its 13 named rewrites does not match exactly once, or if a rewrite's row is not on the page it expects.

```
python tools/docs-migration-notes/split_record.py --dry-run
243 rows in the record, 243 assignments in tools/docs-migration-notes/pages.tsv
24 of 243 rows changed text: 13 had a relative link repointed (13 links), 12 had a broken cross-reference rewritten
verified: 243 rows in, 243 rows out, multisets equal
```

Per-page counts equal `pages.tsv`'s, page by page, in the same output. To check the move independently: `--revision <the commit before this one> --out <dir>` and diff that folder against `docs/migration-notes/`.

**24 of the 243 rows had their text changed; 219 moved byte for byte.** The ticket expected one kind of edit and there were two:

- **13 rows carried a relative link** written from `docs/` (`](users-guide/…)`, `](architecture/…)`, `](perf-baseline.md)`). From a page those need `../` and from a child page `../../`. The script repoints them by the page's depth and prints every one it rewrote. **The ticket did not mention this**; the link check would have caught it, but it is an edit to entry text and belongs in the count.
- **12 rows had a cross-reference the split breaks**, 13 references in all (one row has two).

## The one rule applied to the cross-references, and why it is narrower than the ticket's

The ticket's grep reported 17 rows and said those phrases "name nothing a reader can follow". Measured against where `pages.tsv` actually sends each target, that is not what the set looks like, and the grep both over- and under-counted. The rule applied instead: **rewrite a reference the split breaks, and leave one that still resolves.** Two things break it -

- the target lands on **another page**, so `above`/`below`/`the next section` points at nothing;
- the reference names a **`##` section of the record**, and those headings are gone.

A positional reference whose target lands on the *same* page is left byte for byte: the split preserves record order within a page, so `above` still means above and `below` still means below, and the reference is no looser than it was before the move. Rewriting those would make this commit a rewrite rather than a move.

A broken reference is rewritten to **name its target, and link the page holding it** where that is another page. The 13, each asserted in `REFERENCES` in `split_record.py` to match exactly once and to be on the page expected:

| Was | Now points at |
|---|---|
| `(its own entry below)` | `devices-and-connections.md` |
| `the device's own entry below` | `devices-and-connections.md` |
| `see the entry below` (the PostgreSQL device) | `devices-and-connections.md` |
| `error 130103 (see the next section)` | `d4-language.md` |
| `… and \`InstanceManager.InstanceDirectory\` above` | `../deployment-and-hosting.md` |
| `(see *D4, catalog and libraries*)` (the `System` library version) | `catalog-and-libraries.md` |
| `(see *Platform and deployment*, \`UseServiceConfiguration\`)` | `deployment-and-hosting.md` |
| `the secured-connection entries under *Platform and deployment*` | `deployment-and-hosting.md` **and** `extensions-client-and-protocol/client-and-provider.md` |
| `until the row below removed its one user` | `extensions-engine.md` |
| `(see *D4, catalog and libraries*)` (the table assignment) | `d4-values.md` |
| `(see *Forms and the Windows client*)` (resolution awareness) | the entries on its own page |
| `their own entry under *Platform and deployment*` | its own page |
| `the entries below it carry that` | `extensions-user-interface.md` |

**Where the ticket's count was wrong, in both directions.** Of its 17 rows, 11 are same-page positional references that still resolve and were left alone (`the \`UseServiceConfiguration\` entry above`, `the \`DBFile\` entry above`, `the \`IfNil\` entry above`, four at lines 61-64, four at lines 101-103, and the rows at 172, 191, 272). It missed three cross-page references with other wording (`InstanceManager.InstanceDirectory above`, `the row below removed its one user`, `the entries below it carry that`) and four section citations its pattern did not match (`see *D4, catalog and libraries*` twice, `see *Platform and deployment*, UseServiceConfiguration`, `see *Forms and the Windows client*`). Its claim that "four of the seventeen point at an entry on a different page" measures as five rows of its own set, plus three it missed. **A reviewer wanting to re-derive this should grep for `above|below|next section|preceding|following` over the pre-split record and resolve each target through `pages.tsv`, not trust either count.**

## What else changed, and what to look at

**The gate (`tools/docs-size-check`) now holds one checked set per limit.** `CHECKED` is a tuple of `CheckedSet(name, limit, patterns)`: architecture pages at 1,500, migration notes at 4,000 over `docs/migration-notes.md` and `docs/migration-notes/**/*.md`. `EXCEPTIONS` stays global and empty. Each over-the-limit finding names its limit and set (`1623 words (limit 1500: architecture pages)`), the output gained one line per set before the summary, and `--limit N` now overrides **every** set. A page matched by two sets is measured once, against the first that matches it. `docs/migration-notes.md` is listed literally so a renamed index cannot drop out unnoticed.

**The record's own checker (`check_notes.py`) follows the text.** It read one file; it now reads the index and every page found on disk under `docs/migration-notes/`. What changed in what it enforces:

- an empty `Look for` cell is an **error** (`unfilled`), not a report - the back-fill is finished, so an empty cell is a new entry that skipped the rule;
- three new checks: a table row **on the index** (`index`), and a page that neither the index (`unlinked`) nor `docs/README.md` (`unlisted`) links. That last pair is the failure the link check cannot see - it reports a link pointing at nothing and says nothing about a page nothing points at;
- `--section` and the `section` finding are gone with the `##` headings; `over` and all word counting are gone, because `check_size.py` measures the real files now and two tools printing two counts for one page is a way to be wrong twice;
- `pages.tsv` lost its `section` column (`page`, `key`, `first_words`), ordered by page. `page` is now checked against where the entry actually is: *"entry X is on d4-language.md, not d4-values.md"*.

**`check_notes.py` earned its keep mid-ticket.** The first split wrote `pages.tsv` with the keys from the *pre-transform* text, and the run reported 17 `unkeyed` + 17 `changed` findings naming each row - exactly the silent failure the hash key exists to catch. The script now keys from the row as written.

**`look_for_candidates.py` was broken by the change and repointed, not deleted.** It imported `RECORD` and `section_names`, both gone, and took a `##` section. It now takes a page (or any unique part of its path) and lists the pages when given none. Its use after the back-fill is the author of a new entry, who has to fill the cell in the same commit.

**The append rule now says "the page for the artifact it changes", in four places**: `AGENTS.md` (the pointer at the top and the `docs/` layout row), `docs/contributing/writing-docs.md`, `tickets/rules/10-dataphor.md`, and the index's own maintenance section. `docs/contributing/README.md` carries a pointer with no rule in it and needed only its link checked.

**The count of files stating the 1,500 limit was wrong and is corrected.** `check_size.py`'s comment and `tools/docs-size-check/README.md` said three documents; `docs/contributing/writing-docs.md` states it too, so it is four documents and five files counting the tool. Fixed in all three. `writing-docs.md` also said "four files rather than one", now five.

**Two specific citations repointed; the rest left generic.**

- `docs/contributing/running-the-samples.md` cited the record for the development environment's Help target not shipping → `migration-notes/extensions-user-interface.md`.
- **The ticket said the twelve plan references are all generic. One is not**: `docs/modernization-plan.md:367` linked `migration-notes.md#custom-c-extensions`, an anchor that no longer exists. Repointed at `migration-notes/extensions-client-and-protocol/client-and-provider.md`, which holds both entries it cites (the cursor value-flags array and the provider's session-information object). The link check caught it.
- Left generic, each checked by hand to read sensibly against an index: `AGENTS.md`, the root `README.md`, `docs/README.md`, `docs/contributing/README.md`, `docs/contributing/writing-docs.md`, `docs/users-guide/frontend-clients.md`, `docs/contributing/node-type-checklist.md`, and the other eleven in `docs/modernization-plan.md`.

**The workflow's step names and header comment** said "Architecture page size"; the gate covers two sets now, so both say "Documentation page size". No path filter changed: `check_notes.py` still does not run in CI (`debt-tool-tests-not-run-by-ci` tracks that for the Python tools as a set), and adding `tools/docs-migration-notes/**` to the filter would trigger runs for a tool the workflow does not run.

**The accepted-tradeoff note for the generic source citations is on the index**, as the ticket asked, because the decision has no single code site. The ticket said "about thirty"; measured, it is **28 citations in 17 files** under `src/` and `tests/` - C# comments, three shipped D4 coverage scripts and one project file - none carrying an anchor, so all 28 land on the index correctly.

## Tests

No test is owed for the move itself: `split_record.py` proves it by construction and refuses to write if the proof fails, and the proof is re-runnable. The tests added and changed are for the two gates, where the behaviour changed:

| Test | What it verifies |
|---|---|
| `test_check_size.test_each_set_is_measured_against_its_own_limit` | **new.** 2,000 words is over the limit in the architecture set and within it in the migration notes'; the finding names which limit it was measured against. This is the whole reason the tool holds a list of sets. |
| `test_check_size.test_limit_overrides_every_set` | **new.** `--limit` is a what-if over the whole gate, not over one set. |
| `test_check_notes.test_an_entry_with_no_look_for_cell_is_an_error` | **new.** The report that became an error. |
| `test_check_notes.test_a_page_no_index_links_is_an_error` | **new.** The reachability failure the link check cannot see, from both indexes. |
| `test_check_notes.test_a_table_row_on_the_index_is_an_error` | **new.** An entry appended to the index is an entry no page holds. |
| `test_check_notes.test_an_entry_assigned_to_another_page_is_reported` | **new.** The invariant `pages.tsv`'s `page` column exists for after the split. |
| every other `test_check_size` case | **changed only** to seed one short page per checked set, so a case about one set does not also report the other as empty, and to expect the set lines and the limit-naming in the output. |
| every other `test_check_notes` case | **changed only** to build a page plus two indexes instead of one record, and three-column `pages.tsv` lines. |
| `test_check_notes.test_an_entry_is_counted_the_way_the_size_check_counts_its_line` | **deleted.** It pinned `Entry.words`, which predicted a gate that did not exist yet. The gate measures the files directly now and `Entry.words` is gone, so the test had no subject. |
| `test_check_notes.test_a_section_name_matching_nothing_is_an_error…` | **deleted** with `--section`. |

Run: `python -m unittest discover -s tools/docs-migration-notes` (9 tests) and `-s tools/docs-size-check` (9 tests), both OK. No C# or D4 test is in range of this diff; `dotnet build Dataphor.slnx` is clean (0 errors, 204 pre-existing warnings) and was run because the project's rule says to build first.

## Checks, all clean

```
python tools/docs-link-check/check_links.py docs      539 files, 3943 links, 0 errors, 0 pending, 17 external
python tools/docs-size-check/check_size.py            architecture pages: 23 files, limit 1500
                                                      migration notes: 19 files, limit 4000
                                                      42 files checked, 0 over the limit, 0 excepted
python tools/docs-migration-notes/check_notes.py      243 entries on 18 pages, 0 errors
python -m unittest discover -s tools/docs-migration-notes    OK (9)
python -m unittest discover -s tools/docs-size-check         OK (9)
dotnet build Dataphor.slnx                            0 errors
```

Every new page is UTF-8 with no byte-order mark and CRLF, matching the record; each edited file was read and written with `newline=''` so its own terminators and byte-order-mark state survive, and `git diff --stat` shows content-sized diffs rather than whole-file churn. (`git diff` warns that four LF working-copy files will be converted on the next checkout - `core.autocrlf` is `true` and every blob in `HEAD` is LF, so that warning is pre-existing and nothing in the index changed terminators.) No stray artifact: nothing was written to `tickets/.logs/` and the scratch scripts that applied the prose edits were kept outside the tree.

## What a reviewer should go at first

- **The 11 same-page positional references left alone.** That is the judgment call in this ticket: it narrows the ticket's instruction ("decide one way for all of them") to "rewrite what the split breaks". If a reviewer thinks a bare `the entry below` is bad prose regardless of whether it still resolves, that is a defensible second opinion and a follow-up, not a defect in the move - but it is worth a read of lines 101-104 of the pre-split record (`git show HEAD~1:docs/migration-notes.md`), the loosest of them, before deciding.
- **Whether `pages.tsv` should survive at all.** It was the back-fill's scaffolding, and after the split the pages *are* the assignment. It was kept because it is the one thing that makes an edit to a landed entry's text, or an entry moved between pages, a reported error - this record is append-only by intent. The cost is one line per future entry, and a SHA-1 the author has to copy out of a `check_notes.py` finding. If a reviewer judges that tax not worth the guarantee, retiring the file is a small, clean follow-up: drop `PAGES_TSV` and the four findings that read it.
- **`split_record.py` being kept in `tools/`.** The ticket asked for it there. It can only run against a revision now, and its ongoing use is re-verification; the precedent is `look_for_candidates.py`, a back-fill helper that was also kept. If a reviewer would rather it went, the thing that must survive is the re-verification recipe in `tools/docs-migration-notes/README.md`.
- **The index's length.** 747 words against the ticket's "a few hundred". The page bullets are 18 of the 42 lines and carry the scope descriptions a reader picks pages with; trimming them is the only way down, and it would cost the thing the index is for.
- **Each page's heading and scope sentence**, in `PAGE_TEXT` in `split_record.py`. They are new prose, taken from the taxonomy table in `tools/docs-migration-notes/README.md`, and they are what a reader reads before deciding whether the page is theirs.
