description: Move the three parts of the modernization plan that are records rather than plan - the defect register and the two appendices - onto pages of their own, so the plan itself is shorter, and repoint everything that linked to them.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/modernization-plan.md, docs/modernization-plan/known-defects.md, docs/modernization-plan/appendix-a-spike-results.md, docs/modernization-plan/appendix-b-inventory.md, tools/docs-split-plan/split_plan.py, tools/docs-split-plan/README.md, tools/docs-size-check/README.md, tools/docs-link-check/README.md, docs/README.md, docs/contributing/writing-docs.md, docs/reference/compiler-defines.md, AGENTS.md
difficulty: medium
----
## What this does

`docs/modernization-plan.md` holds three sections that are not plan prose: **Known defects**, a 48-row register of bugs the port has found, and **Appendix A Spike results** and **Appendix B Inventory**, two records of the November 2026 baseline survey. Each moves onto a page of its own under `docs/modernization-plan/`, beside the plan. Every workstream section stays exactly where it is, so every open ticket's `architecture:` anchor keeps resolving and no ticket file is touched.

This is the shape the owner chose on 2026-11-30, recorded in the plan ticket this one replaces. The alternatives weighed and rejected there were: leave the document alone; one page per workstream (which moves every ticket anchor); and a root of stub sections that keep the anchors (a root that is a list of stubs).

## The measurements this is built on, re-measured 2026-12-01

The plan ticket's figures were taken 2026-11-23 and the document has nearly doubled since, so **every number below replaces one in that ticket**. All counts are words of prose outside fenced code blocks - what `python tools/docs-size-check/check_size.py` counts - measured by importing `prose_words` from that tool and applying it per `##` section.

| Section | Lines today | Words | Was, 2026-11-23 |
|---|---|---|---|
| Known defects | 824-876 | 13,697 | 10,641 |
| Appendix A Spike results | 903-936 | 1,264 | - |
| Appendix B Inventory | 937-965 | 358 | - |
| whole document | 1-965 | 70,686 | 36,794 |
| what is left after the move | - | **55,367** | - |

So the move removes 15,319 words, **21.7%** of the document, not the third the plan ticket estimated: the document grew faster than the sections being moved. The owner's reason for the cut was that these three sections are not plan prose, which does not depend on the proportion, so this proceeds as decided - but say the real figure in the handoff rather than repeating the estimate.

**The largest section is now WS6 Windows client and Dataphoria, at 15,433 words** - larger than the defect register. It stays in the plan: splitting the workstream sections is the shape the owner declined, and nothing in this ticket reopens that.

## What points at the three sections

Measured with `git grep` over tracked files, excluding `tickets/complete/` (archived) and the run logs.

- **81 anchored references to the plan.** Exactly **one** names a section that moves: `docs/reference/compiler-defines.md:8` links `../modernization-plan.md#appendix-b-inventory`. **Nothing** links `#known-defects` or `#appendix-a-spike-results`. The other 80 are workstream, `#repository-layout` and `#decisions` anchors - 71 of them the `architecture:` header of a ticket in an open stage, every one a workstream anchor - and none of them moves. (The plan ticket said 39 references and 30 headers; the board has grown since.)
- **3 links inside the plan point into the moved sections** - line 29 (both appendices, in *Where we are starting from*), line 43 (`#known-defects`, in the same table) and line 229 (`#appendix-b-inventory`, in a WS1 work-item row).
- **4 links inside the moved text point back out**, listed under *The move* below.
- **No per-defect anchors exist.** The register is one Markdown table; `K1`...`K48` are table cells, not headings, so there is nothing to repoint. A bare `K<n>` token appears on 26 lines in 16 Markdown files (outside `tickets/complete/` and `legacy/`) and on 34 lines in 20 source and configuration files, some of those matches unrelated text rather than a defect citation. **None is a link**, and none needs rewriting: the register keeps its K numbering, so `K5` still means K5.
- **34 references name the plan file with no anchor.** They still resolve; the file stays.

## The decision this ticket makes: the three new pages stay outside the word-count gate

The owner left this to the planner, with the condition that if the defect register joins `CHECKED` in `tools/docs-size-check/check_size.py` it is split again rather than excepted. **It does not join, and neither do the appendices.**

The gate exists to keep a page a reader *navigates* short enough to read - that is why the architecture pages are capped at 1,500 words and the migration notes, a lookup table a reader greps, at 4,000. The defect register is neither: it is append-only and consulted by number, from tickets, documents and code comments that say "K5" with no link. Both ways of splitting it under a gate make that worse:

- **By area** (the workstream that fixes each defect) is meaningful, but WS2 alone is 8,732 words of the register, so WS2 would have to be split again by sub-area - a judgment call repeated every few weeks as the port finds more defects.
- **By K-number range** is mechanical and stable (a row never moves once written), but it makes every "K5" citation in the repository need a lookup table to find its page.

Doing nothing costs nothing a reader notices, because the expensive part is already fixed by this ticket: a reader of the plan no longer loads 13,697 words of defects, and a reader of the defects no longer loads 55,367 words of plan.

Record this as an accepted tradeoff in `tools/docs-size-check/README.md`, in the *What is deliberately outside every set* table that already carries the plan's row, **with a revisit condition**: split the register by K-number range, the index carrying the ranges, if it passes about 25,000 words (roughly double today) or if anyone starts reading it front to back rather than looking a number up.

## The move

Each new page gets the moved section's heading promoted to `#`, then one sentence of scope, then a back-link, then the moved text - the shape `docs/migration-notes/d4-values.md` already has. For the register:

```
# Known defects

The bugs the port has found, each naming the workstream that fixes it. Cited by number (K1...) from tickets, documents and code comments.

Part of the [modernization plan](../modernization-plan.md); that page says how the register is used.

| # | Defect | Where | Status | Fix in |
...
```

| New page | From | Words of moved text |
|---|---|---|
| `docs/modernization-plan/known-defects.md` | `## Known defects` | 13,697 |
| `docs/modernization-plan/appendix-a-spike-results.md` | `## Appendix A Spike results` | 1,264 |
| `docs/modernization-plan/appendix-b-inventory.md` | `## Appendix B Inventory` | 358 |

The file names are the current heading slugs, so `# Appendix B Inventory` on the new page still slugs to `appendix-b-inventory` and the one inbound link can keep or drop its fragment.

**Apart from the promoted heading, exactly four lines of the moved text change, all of them links written from `docs/` that now sit one folder deeper:**

| Line today | Destination today | Destination on the new page |
|---|---|---|
| 905 (Appendix A) | `#repository-layout` | `../modernization-plan.md#repository-layout` |
| 907 (Appendix A) | `#ws4-catalog-store` | `../modernization-plan.md#ws4-catalog-store` |
| 939 (Appendix B) | `#repository-layout` | `../modernization-plan.md#repository-layout` |
| 957 (Appendix B) | `reference/compiler-defines.md` | `../reference/compiler-defines.md` |

The register contains no links at all.

**And one defect met along the way, fixed here because this ticket is what moves the row.** Line 868, the K41 row, contains an unescaped pipe character inside inline code - the two coverage-script filters are written as one backquoted term with a pipe between them - so GitHub renders that row with six columns and its Status and Fix in cells shift one place right. Escape the pipe as `\|`. It is the only malformed row of the 48; the script asserts that every row has five cells, which is both how the fix is proved and how a second one would be caught. No test: a Markdown rendering fix at one site, with the assertion standing in for a checker nobody else would run.

## The script

Both the move and the reference rewrite are done by a script, not by hand, and the script is committed so the move stays checkable rather than trusted. `tools/docs-migration-notes/split_record.py` is the precedent, and the review of that split found that keeping it was what made the move provable. Put this one at **`tools/docs-split-plan/split_plan.py`** with a short `README.md` carrying the re-verification recipe. A tool folder for a one-time move is a real cost, accepted for that reason; the alternative considered was running it from the ticket and pasting it into the handoff, which makes the move unreproducible the moment the session ends.

Interface, following `split_record.py`:

- `--revision REV` (**required** - there is no revision at or after the split it can read, so a default would be a trap).
- `--out DIR` writes the four files under `DIR` instead of in place, which is the re-verification mode: `split_plan.py --revision <split>^ --out <dir>`, then a diff of `<dir>` against the landed files must be empty.
- It refuses to write anything unless every assertion below passes, and prints what it checked.

**What it must assert, and print:**

- Each of the three `## ` heading lines is found **exactly once**; each section runs to the next `## ` line or to end of file.
- Each page's moved body, with the four named link rewrites and the K41 escape **reversed**, is **byte-identical** to the text cut from the revision. This is the owner's "byte-identical apart from the heading levels" condition, stated as a reversible transform so that the added title, scope sentence and back-link are the only new bytes.
- Each of the four link rewrites matches **exactly once**, inside the section named.
- Each `| K` row of the register has **exactly five cells** (before the escape, one row fails - K41; after, all 48 pass).
- Each of the three inbound links in the retained plan is rewritten exactly once and lands on the page named.
- The retained plan contains no run of two blank lines (removing the register joins line 823, blank, to line 877, `## Risks`, which is correct; removing both appendices leaves the file ending on a blank line, which is not) and ends with exactly one line terminator.
- All four files are **CRLF with no byte-order mark**, which is what the plan and every other file in this diff are today.
- A scan of tracked files, excluding `tickets/complete/`, `legacy/`, `.runs/` and `tickets/.logs/`, finds **zero** remaining `modernization-plan.md#known-defects`, `modernization-plan.md#appendix-a-spike-results` and `modernization-plan.md#appendix-b-inventory`, and reports the before and after count of references to the plan, so that the 80 which must not change can be seen not changing.
- The word count of all four files, measured by importing `prose_words` from `tools/docs-size-check/check_size.py`, for the README table.

## The prose that has to change with it

The plan keeps **no stub sections**: nothing links the two anchors being retired, so a stub would serve no reader, and the owner declined the stub shape. What the plan gains instead:

- **`docs/modernization-plan.md`** - the *Known defects* bullet of *How to use this document* (line 11) links the register's page; the *Appendix A* and *Appendix B* links on line 29 and the *Known defects* link on line 43 become cross-file links; the `#appendix-b-inventory` link on line 229 likewise; the *Each known defect is fixed inside the named work item* bullet of *Guidance for cutting tickets* (line 899) links the register. Add one sentence to *How to use this document* naming the three pages and saying they were part of this document, so that a reader who remembers a section finds it. The bare prose mentions of "the Appendix A compile patches" (lines 238, 239, 781) keep their wording - the appendices keep their names.
- **`AGENTS.md:7`** describes the plan as "workstreams, decisions, sequencing, known defects". The defects are no longer in it; point that phrase at the register's page.
- **`docs/README.md`**, *Project documents* - the Modernization plan bullet gains three sub-bullets, one per page, in the shape the Migration notes bullet already uses. **This is the only thing that makes the new pages reachable, and no check will tell you if you forget it** (see *Edge cases*).
- **`docs/contributing/writing-docs.md:26`** lists the documents that sit at the top of `docs/`, "the pages under `migration-notes/`" among them. Add the pages under `modernization-plan/`.
- **`docs/reference/compiler-defines.md:8`** - the one inbound anchored link, repointed to `../modernization-plan/appendix-b-inventory.md`.
- **`tools/docs-size-check/README.md`**, *What is deliberately outside every set* - the plan's row updates its word count to the re-measured figure and loses its "Its own split is ticket `debt-split-the-modernization-plan`" clause, which this ticket closes; the three new pages get rows with the reasoning above; the register's row carries the accepted-tradeoff `NOTE:` with its revisit condition.
- **`tools/docs-link-check/README.md`** - park one tripwire `NOTE:` in *Known simplifications*: the checker reports a link that points at nothing and never a page that nothing points at, so a new page under `docs/` is reachable only because someone remembered to index it. Fine today - a sweep of all 539 pages under `docs/` finds **zero** that nothing links - and the migration-notes set has its own reachability check in `tools/docs-migration-notes/check_notes.py`. The condition that trips it: the first orphan page found, or a second page set growing its own one-off check, at which point one general check over `docs/` replaces both.

**Not changed, deliberately**, so that the next reviewer does not re-file them: the root `README.md:93` ("the full plan, with evidence and sequencing") still reaches the appendices by one link from the plan; `tickets/rules/10-dataphor.md`, because every anchor it names and its example `#ws3-test-suite` are untouched; `CHECKED` in `check_size.py` and its tests, because no set changes; the WS8 work-item table, which carries no row for this work and carried none for the migration-notes split either; and `docs/migration-notes/`, because reorganizing this repository's own project documentation is not something an application, a deployment script or a custom extension can notice - there is no migration note here.

## Edge cases & interactions

- **The four relative links inside the moved text are all gated.** Left unrewritten, `#repository-layout` and `#ws4-catalog-store` become fragments with no matching heading on their new page, and `reference/compiler-defines.md` resolves to `docs/modernization-plan/reference/compiler-defines.md`, which does not exist. `python tools/docs-link-check/check_links.py docs` reports all three kinds. Verify by running it, not by reasoning about it.
- **The three inbound links in the plan are gated the same way** - a dangling fragment in `docs/modernization-plan.md`.
- **References from outside `docs/` are not gated.** The link check scans `docs/` only, so a stale link in `AGENTS.md`, the root `README.md` or a ticket would pass CI. That is why the script's repo-wide zero-remaining-references assertion is part of the proof and not a nicety. Today only one inbound anchored link exists and it happens to be inside `docs/`; do not let that make the assertion look optional.
- **A page nothing links to is invisible and nothing reports it.** The one failure mode of this ticket that no check catches: forget the `docs/README.md` sub-bullets and the three pages exist, resolve, and are reachable from the plan's prose only. Handled by doing it, by the tripwire `NOTE:` above, and by the reviewer checking the index.
- **The board moves under you.** Other agents commit to `tickets/` while this runs and a human may be promoting tickets. Touch no ticket file: none needs touching, because no open ticket links a moved anchor. The script's final repo-wide assertion is what catches a ticket that arrives mid-run naming one; `tickets/complete/` and the run logs are excluded from both the rewrite and the assertion, as the owner specified.
- **Boundary blank lines.** Asserted, not eyeballed - see the assertion list.
- **Byte-for-byte is the claim, so encoding counts.** The plan is CRLF with no byte-order mark, as is every other file in this diff. A script that writes bare newlines would rewrite all 965 lines and bury the real change. Asserted for all four files.
- **Heading levels.** Neither appendix nor the register has a `###` subheading, so only the first line of each page changes level. If the script finds one, it must stop rather than guess.
- **Slug collisions.** `# Appendix B Inventory` alone on its page slugs to `appendix-b-inventory`, the same anchor as today, so the inbound link resolves with or without its fragment. Check the other two the same way.
- **Quoted word counts go stale fast.** This document grew 18 words between the size-check README's 2026-11-30 measurement and this ticket's. Re-measure every number you write and every number you update, with the tool, at the end - not from this ticket.

## Tests

**None, and none owed.** No subsystem's behaviour changes: this moves Markdown and repoints links. What stands in for tests is the script's own refusal to write when any assertion fails, plus the three documentation gates and the re-verification diff. Do not add a unit-test file for the script - its assertions *are* the test, and a test that re-ran them over a fixture would be testing the fixture.

## TODO

- [ ] Re-measure, with `prose_words` from `tools/docs-size-check/check_size.py`: the whole plan, the three sections, and what the plan is left with. Confirm the table above or correct it in the handoff.
- [ ] Write `tools/docs-split-plan/split_plan.py` with `--revision` (required) and `--out`, carrying every assertion listed under *The script*. Run it with `--out` into the scratchpad first and read the four files before writing anything in place.
- [ ] Run it in place: create the three pages under `docs/modernization-plan/` with their title, scope sentence and back-link, cut the three sections from the plan, apply the four link rewrites and the K41 pipe escape.
- [ ] Rewrite the plan's own three inbound links, and add the sentence to *How to use this document* naming the three pages.
- [ ] Repoint the register in `AGENTS.md:7` and in the *Guidance for cutting tickets* bullet; repoint `docs/reference/compiler-defines.md:8`.
- [ ] Index the three pages in `docs/README.md` under the Modernization plan bullet, and add `modernization-plan/` to the list in `docs/contributing/writing-docs.md:26`.
- [ ] Update the *What is deliberately outside every set* table in `tools/docs-size-check/README.md`: the plan's row (new count, and drop the clause naming this ticket), three new rows, and the accepted-tradeoff `NOTE:` with its revisit condition on the register.
- [ ] Park the reachability tripwire as a `NOTE:` in `tools/docs-link-check/README.md`.
- [ ] Write `tools/docs-split-plan/README.md`: what the script did, and the recipe that re-proves it (`--revision <split>^ --out <dir>`, then diff), with the `git log --grep` that survives a rebase.
- [ ] Verify: `python tools/docs-link-check/check_links.py docs`, `python tools/docs-size-check/check_size.py`, `python -m unittest discover -s tools/docs-size-check`, `python tools/docs-migration-notes/check_notes.py`, and the script's own re-verification diff. Then `dotnet build Dataphor.slnx` - the project rule is unconditional and the diff should leave the warning count unchanged.
- [ ] Handoff: the real figures, the four moved-text link rewrites, the K41 fix with the row before and after, the before and after reference counts, what you ran, and the two judgment calls recorded here (the new pages stay outside `CHECKED`; no stub sections in the plan) so that the reviewer weighs them rather than rediscovering them.
