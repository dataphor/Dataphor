description: The three parts of the modernization plan that were records rather than plan - the defect register and the two appendices - are now pages of their own, and everything that pointed at them points at the new pages.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/modernization-plan.md, docs/modernization-plan/known-defects.md, docs/modernization-plan/appendix-a-spike-results.md, docs/modernization-plan/appendix-b-inventory.md, tools/docs-split-plan/split_plan.py, tools/docs-split-plan/README.md, tools/docs-size-check/README.md, tools/docs-link-check/README.md, docs/README.md, docs/contributing/writing-docs.md, docs/reference/compiler-defines.md, AGENTS.md
difficulty: medium
----
## What landed

Three sections of `docs/modernization-plan.md` are now pages under `docs/modernization-plan/`, written and verified by a committed script rather than by hand:

| New page | Words | Of which moved byte for byte |
|---|---|---|
| `docs/modernization-plan/known-defects.md` | 13,733 | 13,697 (50 lines) |
| `docs/modernization-plan/appendix-a-spike-results.md` | 1,302 | 1,264 (31 lines) |
| `docs/modernization-plan/appendix-b-inventory.md` | 400 | 358 (27 lines) |

The plan went from 70,686 words over 965 lines to **55,413 over 849** — the move took 15,319 words, **21.7%**. Every workstream section stayed where it was: the plan's `## ` headings are unchanged apart from the three that left, so **no ticket file was touched**.

**The reference count, measured by the script, before and after.** 127 references to the plan over 101 files before, 89 of them anchored; 119 over 102 files after, 83 anchored. Five of the 89 named a section that moves, and only **one of those was a link anyone could follow** — `docs/reference/compiler-defines.md:8`, repointed; the other four were the implement ticket quoting the anchors as the strings it was searching for, and that ticket is gone. The rest of the drop is that same ticket's own `architecture:` header and prose. Of the 83 that remain, 3 are the new pages' own links back into the plan (two `#repository-layout`, one `#ws4-catalog-store`) and 80 are elsewhere — **every one of them a workstream, `#repository-layout` or `#decisions` anchor, none of which moved.** These counts move with the board, so re-run the script rather than trusting the numbers if a ticket has landed since.

The plan ticket's measurement table was re-measured before anything was written and was correct to the word — 13,697 / 1,264 / 358 / 70,686 / 55,367 — so there is nothing to correct in it. The only figure worth repeating in a review is the one the plan ticket already flagged: the cut is 21.7%, not the third an earlier estimate had, because the document grew faster than the sections being moved. The largest section is now WS6 Windows client and Dataphoria at 15,433 words, larger than the register, and it stays.

## Five lines of the moved text changed, and nothing else

Four are links that were written from `docs/` and are read from one folder deeper now; the fifth is a defect fixed because this is the commit that moved the row.

| On | Was | Is |
|---|---|---|
| Appendix A | `[reorganization](#repository-layout)` | `[reorganization](../modernization-plan.md#repository-layout)` |
| Appendix A | `[WS4](#ws4-catalog-store)` | `[WS4](../modernization-plan.md#ws4-catalog-store)` |
| Appendix B | `[Repository layout](#repository-layout)` | `[Repository layout](../modernization-plan.md#repository-layout)` |
| Appendix B | `](reference/compiler-defines.md)` | `](../reference/compiler-defines.md)` |
| K41 row | `` `Name~Atomicity|Name~References` `` | `` `Name~Atomicity\|Name~References` `` |

**The K41 fix, before and after.** GitHub's table parser splits a row on every `|` that is not backslash-escaped, inside inline code as readily as outside it, so that row rendered with **six** cells and its last two sat one place right: `Status` showed the tail of the Where cell and `Fix in` showed `fixed`. With the pipe escaped it has five cells, `Status` is `fixed` and `Fix in` is ``WS2 `bug-work-after-a-half-committed-level-is-torn` `` — seen, not reasoned about, by reading the cells back out of the landed page. It was the only malformed row of the 48.

## How to check it without trusting it

`tools/docs-split-plan/split_plan.py` did the whole move and refuses to write unless every check passes. The one that carries the claim is stated as a reversible transform: each page's body, with the five rewrites above *undone*, must be byte-identical to the text cut from the revision — so the title, the one sentence of scope and the back-link are provably the only new bytes. `tools/docs-split-plan/README.md` has the re-verification recipe; the short form, which was run and came back clean on all four files:

```
python tools/docs-split-plan/split_plan.py --revision <the split>^ --out <dir>
# then compare <dir>/docs/... with the files that commit landed (not the working copy: the plan keeps changing)
```

The other checks the script makes and prints: each of the three `## ` headings found exactly once and no `###` inside a moved section; each of the four link rewrites matching exactly once inside the section named; every `| K` row five cells (one fails before the escape, all 48 pass after); each of the plan's own four links into a moved section repointed and none left; the retained plan with no run of two blank lines and exactly one trailing terminator; all four files CRLF with no byte-order mark; and a repository-wide scan finding nothing that still points at a moved anchor.

## Three judgment calls to weigh rather than rediscover

**The three new pages stay outside the word-count gate.** The plan ticket left this to the planner and it was decided: they are not added to `CHECKED` in `tools/docs-size-check/check_size.py`. The register is append-only and consulted *by number* — tickets, documents and code comments say "K5" with no link — so it is not a page anyone navigates, and both ways of splitting it under a gate cost more than they pay: by workstream, WS2 alone is **8,732 of its 13,697 words** (measured, 22 of the 48 rows) and would need re-splitting by sub-area every few weeks; by K-number range, mechanical and stable, every "K5" citation in the repository then needs a lookup table. Recorded as an accepted-tradeoff `NOTE:` on the register's row of the *What is deliberately outside every set* table in `tools/docs-size-check/README.md`, with the revisit condition the owner asked for: split by K-number range, the index carrying the ranges, if it passes about 25,000 words or if anyone starts reading it front to back.

**No stub sections in the plan.** Nothing linked `#known-defects` or `#appendix-a-spike-results`, and the one inbound `#appendix-b-inventory` link was repointed, so a stub would serve no reader; the owner declined the stub shape. What the plan gained instead is a bullet at the end of *How to use this document* naming the three pages and saying they used to be sections of it, so a reader who remembers a section finds it. **Placement is a judgement:** it sits after the "Verified"/"static" bullet, which reads as a closing note about the document's shape — move it up beside the *Known defects* bullet if that reads better to you.

**The repo-wide scan ignores an occurrence inside a backquoted code span.** The plan ticket's exclusion list (`tickets/complete/`, `legacy/`, `.runs/`, `tickets/.logs/`) did not anticipate that the ticket driving the split *quotes* the retired anchors as the strings it is searching for — and so does `tools/docs-split-plan/README.md`, and so does this handoff. So the scan fails on an occurrence a reader could follow (a Markdown link, or a ticket's `architecture:` header, neither of which is ever backquoted) and merely counts one inside backticks. The script also excludes its own source, which is the one file that has to name the retired anchors in order to check that nothing else does. Both exclusions are documented at the code. The backtick test is `line.count("`", 0, column) % 2 == 1` — deliberately rough, and the thing to argue with if you want to argue with something.

## Two places the implementation departs from the plan ticket's wording

- **"Byte-identical" means after line-ending normalization to CRLF**, which is what a working copy holds. `core.autocrlf` is `true` in this repository and `.gitattributes` sets no `text` rule for Markdown, so the plan is CRLF on disk and **LF in the index**: `git show` hands back the LF form, and a literal byte comparison against it would differ on all 965 lines and prove nothing. `decode()` normalizes and says why; a separate check reads the plan off disk and asserts it really is CRLF with no byte-order mark, so the newline choice is checked rather than assumed.
- **The scan is one `git grep`, not a read of every tracked file.** The first version read each of the 4,500 tracked files at the revision, one `git show` apiece, and was killed after two minutes. `git grep -n -I -F` does it in one call, and the four files the script is about to write stand in for their own paths, which is what keeps the scan a *pre-write* gate rather than an after-the-fact report.

## What was run

- `python tools/docs-link-check/check_links.py docs` — **542 files, 3,954 links, 0 errors** (539 pages before the move). This is the check that catches the four moved-text links left unrewritten and the plan's own dangling fragments; it was run, not reasoned about.
- `python tools/docs-size-check/check_size.py` — 42 files, 0 over the limit, 0 excepted. `python -m unittest discover -s tools/docs-size-check` — 9 tests, OK.
- `python tools/docs-migration-notes/check_notes.py` — 243 entries on 18 pages, 0 errors. `python -m unittest discover -s tools/docs-migration-notes` — 9 tests, OK. `python -m unittest discover -s tools/docs-link-check` — 14 tests, OK.
- `split_plan.py --revision HEAD --out <scratch>` then `cmp` against the landed files: **byte-identical on all four**.
- `dotnet build Dataphor.slnx` — **0 errors, 204 warnings**, 46 s. No `.cs`, `.csproj` or props file is in this diff, so the warning count cannot have moved; the build is run because the project rule is unconditional.

**No tests, and none owed.** No subsystem's behaviour changes — this moves Markdown and repoints links. The script's refusal to write when a check fails *is* the test, plus the three documentation gates and the re-verification diff; a unit test wrapped around the script would be testing a fixture. The K41 fix is a one-site Markdown rendering fix whose proof is the five-cell assertion over all 48 rows.

## Known gaps, for the reviewer

- **The orphan figure in the new tripwire is not reproducible from the repository.** `tools/docs-link-check/README.md` gained a tripwire `NOTE:` saying the checker reports a link that points at nothing and never a page that nothing points at — so a new page under `docs/` is reachable only because someone remembered to index it. The figure in it (542 pages under `docs/`, **zero** that nothing links, 2026-12-01) was measured with a throwaway script in the scratchpad, which is gone; nothing in the tree reproduces it. That is the tripwire's own point — its trip condition is the first orphan found, or a second page set growing its own one-off check, at which point one reachability check over `docs/` replaces both. If you would rather the number were not quoted without a committed way to re-take it, cut the number and keep the condition.
- **`docs/modernization-plan/` has no `README.md`**, so a GitHub reader who clicks the folder sees a file list. This mirrors `docs/migration-notes/`, which has none either and is indexed from `docs/migration-notes.md`; the three pages are indexed from `docs/README.md` and from the plan. Left as it is for consistency, not because it was overlooked.
- **The WS12 work item `hygiene-remove-net-spike` says it will delete "the references to it in `AGENTS.md`, Appendix A and the WS1 notes".** Appendix A is a page now rather than a section; the work item's wording still reads correctly because the appendix kept its name, but whoever works it will be editing `docs/modernization-plan/appendix-a-spike-results.md`. Not changed here — rewording a work item for a file move is churn, and `docs/README.md` and the plan's *How to use this document* both say where the page is.
- **A tool folder for a one-time move is a real cost.** Accepted for the reason the migration-notes split's review found: keeping the script is what makes the move provable rather than trusted. If you disagree, the thing to weigh is whether the re-verification recipe in `tools/docs-split-plan/README.md` is worth the folder — not whether the move is correct, which the recipe settles either way.

## What to check

- The index entries, because **no check catches a missing one**: `docs/README.md` (three sub-bullets under the Modernization plan bullet, in the shape the Migration notes bullet uses), `docs/contributing/writing-docs.md` (the list of documents at the top of `docs/`), `AGENTS.md` (the plan's bullet no longer claims to contain the known defects and points at their page).
- `docs/reference/compiler-defines.md:8`, the one inbound anchored link that existed, now `../modernization-plan/appendix-b-inventory.md`.
- The `NOTE:` lines: the accepted tradeoff in `tools/docs-size-check/README.md` and the tripwire in `tools/docs-link-check/README.md`. Both are one line of prose each and are the record of a decision, so read them as a decision rather than as documentation.
- Re-run the recipe in `tools/docs-split-plan/README.md` against the implement commit if you want the move proved independently; it takes under a minute.
