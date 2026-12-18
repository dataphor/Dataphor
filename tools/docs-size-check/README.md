# docs-size-check — word-count gate for the architecture and migration-notes pages

Counts the words of each gated documentation page and fails when one has grown past its set's limit, so that a page set stays hierarchical instead of growing back into one long page: `docs/architecture.md` a short overview with one page per subsystem under `docs/architecture/`, and `docs/migration-notes.md` an index with one page per kind of thing an application contains under `docs/migration-notes/`. It needs nothing beyond Python 3: one file, standard library only, no network.

## Run it

```
python tools/docs-size-check/check_size.py                    # the gate: every set, each at its own limit
python tools/docs-size-check/check_size.py --limit 0          # print every page's word count
python tools/docs-size-check/check_size.py --root C:\temp\tree
python -m unittest discover -s tools/docs-size-check          # its tests
```

Output is one line per finding, paths relative to the repository root with forward slashes as the link checker prints them, then one line per set, then a summary line (files checked, how many over their limit, how many excepted):

```
docs/architecture/x.md: 1623 words (limit 1500: architecture pages)   an error
docs/architecture/x.md: 1623 words (exception: <reason>)              reported, not an error
docs/architecture/x.md: missing                                       an error: a literal path in a set that does not exist
migration notes matched no files                                      an error
architecture pages: 23 files, limit 1500                              one per set, after the findings
```

A finding names the limit it was measured against, because with more than one set a word count alone does not say what to fix.

Exit code 0 when there is no error, 1 when there is, 2 for bad arguments (a `--root` that is not a folder, a negative `--limit`).

- No arguments is what the gate runs: every configured set at its own limit, resolved against the repository root. The root is derived from the script's own path, so the tool runs from any working directory and needs no `.git`.
- `--root DIR` resolves the sets against another folder instead. This is what lets the tests exercise the real configuration without writing into `docs/`.
- `--limit N` applies one limit to **every** set for a what-if; the gate always uses the configured limits. `--limit 0` reports every page of every set with its count, which is the way to see how much of its budget each page has left.

`check(root, limit, checked, exceptions)` returns a report of the findings, so the tests do not have to parse the output. `limit` is `None` for each set's own.

## What is checked

`CHECKED` in `check_size.py` holds one checked set per limit, each a name, a limit and repository-relative glob patterns:

| Set | Limit | Pages |
|---|---|---|
| architecture pages | 1,500 | `docs/architecture.md`, `docs/architecture/**/*.md` |
| migration notes | 4,000 | `docs/migration-notes.md`, `docs/migration-notes/**/*.md` |

A pattern with no glob character (each set's root page) must exist — a page renamed without updating the list would otherwise drop out of the gate unnoticed — and a set that matches no files is an error. A glob that matches nothing is not. A page matched by two sets is measured once, against the first set that matches it.

**The two limits differ because the pages differ.** The architecture pages are prose a reader navigates and 1,500 words is about as much of that as one page should hold. The migration-notes pages are a lookup table a reader greps, 40,000 words of it over a taxonomy with fourteen members: a 1,500-word cap would force about twenty-seven leaf pages, so the extra splits would have to be made by subsystem — the producer's taxonomy that record's whole criterion rejects — and would multiply the chance of a landing entry being filed on the wrong page. [`tools/docs-migration-notes/README.md`](../docs-migration-notes/README.md) works the number out in full and owns it.

The architecture set's 1,500 is written down in four other places — the hierarchy rule in `AGENTS.md`, which names this file as well; the architecture-documentation rule in `tickets/rules/10-dataphor.md`; WS8 of `docs/modernization-plan.md`; and the architecture-pages section of `docs/contributing/writing-docs.md` — so a change to it has to be made in all four, five files counting this tool. Each of the four names this folder beside the number, so `grep -rn docs-size-check` finds them all.

A **word** is a whitespace-separated token outside fenced code blocks, counted as `wc -w` counts it. Markdown punctuation counts too: a `##` marker is a word, so is a table row's leading `|`. This is deliberately a *budget* for how long a page may get, not a measurement of its prose — a page a few words either side of the limit is at the limit, and the number is not worth arguing with. Fenced code is excluded so that a diagram or a long code sample cannot force a page to split.

Fenced code blocks follow the same rule as the link checker (`tools/docs-link-check/check_links.py`), so that the two tools agree on what is prose: a line indented at most three spaces whose content starts with three or more backticks or tildes opens a block; a line of the same character repeated at least as many times and nothing else closes it (backticks do not close a tilde fence); an unclosed fence runs to the end of the file; and a backtick fence whose info string contains a backtick is inline code rather than a fence. That last guard matters, because mistaking inline code for a fence would silently *undercount* a page and let an oversized one pass. Unlike the link checker, a fence indented four spaces or more inside a list item is counted as prose: over-counting can only fail a page early, never let one through. HTML comment text is blanked before a line is tested, in the same order as the link checker does it, so a line of backticks inside an HTML comment is not a fence — were it taken for one, everything after it would drop out of the count — and a comment's own words are not prose.

Files are read as UTF-8 with or without a byte-order mark, and CRLF is handled. A file that is not valid UTF-8 is an error (`cannot read as UTF-8`), not a crash.

## When the check fails

**Split the page. Do not raise the limit, and do not add an exception.** The shape to split into is the one both sets already have: a parent page beside a folder of the same name holding its children, with the parent keeping the overview and linking to each child. So a `docs/architecture/catalog-and-store.md` that outgrows the limit becomes a shorter `docs/architecture/catalog-and-store.md` beside `docs/architecture/catalog-and-store/` holding one page per part. A migration-notes page splits the same way, and `docs/migration-notes/d4-language.md` has two children already. The point of the limit is that the hierarchy keeps forming on its own; a raised limit or a new exception is the one change that stops it.

```
NOTE: the pages nearest their limit, re-measured 2026-12-13. Architecture: third-party-code.md (1,498),
third-party-code/resource-guard.md (1,496), value-lifetime.md (1,495), sessions-processes-plans.md
(1,491), devices.md (1,488) and catalog-and-store.md (1,487) - six pages with no room for a sentence, so
the next ticket with text for one of them splits it first. operand-ownership.md was *at* 1,500 until
debt-split-the-operand-ownership-architecture-page split it on its own rather than make the next ticket
with a sentence for it pay, moving the lending section to operand-ownership/lending-a-value.md: the
parent is 830 and the child 834, which is what a split buys and what the six above are each worth doing
for. devices.md was split the same way before it (bug-pgsql-device-boolean-column-is-an-integer, the
PostgreSQL-device paragraph to devices/postgresql-device.md) and has since grown back to within a dozen
words of the cap, which is why re-measuring beats reading a figure here. Migration notes, re-measured
2026-12-17: that set grows with every landing entry and its pages are back near the limit, the largest
being d4-language.md (3,821), extensions-user-interface.md (3,815), the-postgresql-device.md (3,781) and
devices-and-connections.md (3,775) - each within an entry or two of the 4,000, so a ticket with an entry
for one of them expects to cut a child first. Two were cut that way on 2026-12-17 by
security-instance-key: devices-and-connections.md, which stood at 3,996 before it, and
deployment-and-hosting.md, which the same ticket's entry put 18 words over. Which page is nearest changes
with every landing entry, so re-measure with --limit 0 rather than reading these figures. When one
trips the check, split that page into a parent page beside a folder of the same name rather than
raising it.
```

`EXCEPTIONS` maps a page to the reason it is allowed over the limit. **It is empty, and is meant to stay empty.** It exists for a page whose length is not a choice — generated content, say — and an entry in it is a decision for a human to make, not a way past a red gate.

## What is deliberately outside every set

These documents are long and are in no set of `CHECKED`. Do not add them: the reasons are not about their size.

| Document | Words | Why it is outside |
|---|---|---|
| `docs/modernization-plan.md` | 70,646 | It is the anchor every ticket names, one per workstream section; splitting those sections moves those anchors, which is a decision of its own. |
| `docs/modernization-plan/known-defects.md` | 22,538 | NOTE: accepted tradeoff — the defect register is append-only and consulted **by number**, from tickets, documents and code comments that say "K5" with no link, so neither way of splitting it under a gate pays for itself: by the workstream that fixes each defect, WS2 alone was 8,732 of the 13,733 words it held when this was decided and would need re-splitting by sub-area every few weeks as the port finds more; by K-number range, mechanical and stable, every "K5" citation in the repository then needs a lookup table to find its page. Kept outside the gate; revisit by splitting it by K-number range, with the index carrying the ranges, if it passes about 25,000 words - roughly double that 13,733, and not far above the count beside this row now - or if anyone starts reading it front to back rather than looking a number up. |
| `docs/modernization-plan/appendix-a-spike-results.md` | 1,411 | A record of what one survey measured, with the procedure that reproduces it, not prose a reader navigates. |
| `docs/modernization-plan/appendix-b-inventory.md` | 400 | The same: what that survey counted. |
| `docs/perf-baseline.md` | 3,828 | A record of measurements with the procedure that produced them, not architecture prose. |
| `docs/coverage-report.md` | 3,845 | The same: the output of one measured run. |
| `docs/precompilation-research.md` | 6,914 | The same: what one research pass measured, with the procedure that reproduces it and the recommendation it supports. |
| the converted user, developer and reference documentation | — | Its structure comes from the books it was converted from. |

Counts re-measured 2026-12-18 with this tool's own rule (`--limit 0` against a set holding them). They drift with every ticket that edits one of these pages, so re-measure the row rather than trusting the figure beside it. `docs/migration-notes.md` used to be on this list; it is inside the gate now, as the index of the second set. The plan's three record pages joined it when `debt-split-the-modernization-plan` moved them out of the plan — `tools/docs-split-plan/README.md` says what that move did.

## CI

`.github/workflows/docs.yml` runs the check on every push and pull request that touches `docs/`, this tool or the workflow itself, so both sets are gated. Nothing else gates: `.github/workflows/build.yml` ignores `docs/**` on purpose. `tools/docs-migration-notes/check_notes.py`, which checks the migration-notes pages' table shape and search terms, runs in that workflow too.

These tests run elsewhere — in `.github/workflows/hygiene.yml`, whose *Tool unit tests* step finds every `tools/*/test_*.py` and runs it, so this folder is covered without any step naming it.
