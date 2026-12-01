description: The three parts of the modernization plan that were records rather than plan - the defect register and the two appendices - are now pages of their own, and everything that pointed at them points at the new pages.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/modernization-plan.md, docs/modernization-plan/known-defects.md, docs/modernization-plan/appendix-a-spike-results.md, docs/modernization-plan/appendix-b-inventory.md, tools/docs-split-plan/split_plan.py, tools/docs-split-plan/README.md, tools/docs-size-check/README.md, tools/docs-link-check/README.md, docs/README.md, docs/contributing/writing-docs.md, docs/reference/compiler-defines.md, AGENTS.md
----
## What landed

Three sections of `docs/modernization-plan.md` are now pages under `docs/modernization-plan/`, written and verified by a committed script rather than by hand (`ticket(implement): debt-split-the-modernization-plan`):

| New page | Words | Of which moved byte for byte |
|---|---|---|
| `docs/modernization-plan/known-defects.md` | 13,733 | 13,697 (50 lines) |
| `docs/modernization-plan/appendix-a-spike-results.md` | 1,302 | 1,264 (31 lines) |
| `docs/modernization-plan/appendix-b-inventory.md` | 400 | 358 (27 lines) |

The plan went from 70,686 words over 965 lines to **55,413 over 849** — the move took 15,319 words, **21.7%**. Every workstream section stayed where it was: the plan's `## ` headings are unchanged apart from the three that left, so **no ticket file was touched** and every ticket's `architecture: docs/modernization-plan.md#ws<n>-…` anchor still resolves.

Five lines of the moved text changed, and nothing else. Four are links that were written from `docs/` and are read from one folder deeper now; the fifth is a defect fixed because this is the commit that moved the row.

| On | Was | Is |
|---|---|---|
| Appendix A | `[reorganization](#repository-layout)` | `[reorganization](../modernization-plan.md#repository-layout)` |
| Appendix A | `[WS4](#ws4-catalog-store)` | `[WS4](../modernization-plan.md#ws4-catalog-store)` |
| Appendix B | `[Repository layout](#repository-layout)` | `[Repository layout](../modernization-plan.md#repository-layout)` |
| Appendix B | `](reference/compiler-defines.md)` | `](../reference/compiler-defines.md)` |
| K41 row | `` `Name~Atomicity|Name~References` `` | `` `Name~Atomicity\|Name~References` `` |

**The K41 fix.** GitHub's table parser splits a row on every `|` that is not backslash-escaped, inside inline code as readily as outside it, so that row rendered with **six** cells and its last two sat one place right: `Status` showed the tail of the Where cell and `Fix in` showed `fixed`. With the pipe escaped it has five cells, `Status` is `fixed` and `Fix in` is ``WS2 `bug-work-after-a-half-committed-level-is-torn` ``. It was the only malformed row of the 48, and the script checks every `| K` row for five cells, which is both how the fix is shown to work and how a second one would be caught.

**How to check it without trusting it.** `tools/docs-split-plan/split_plan.py` did the whole move and refuses to write unless every check passes. The one that carries the claim is stated as a reversible transform: each page's body, with the five rewrites above *undone*, must be byte-identical to the text cut from the revision — so the title, the one sentence of scope and the back-link are provably the only new bytes. `tools/docs-split-plan/README.md` has the re-verification recipe.

### Three judgment calls recorded rather than left to be rediscovered

**The three new pages stay outside the word-count gate.** They are not added to `CHECKED` in `tools/docs-size-check/check_size.py`. The register is append-only and consulted *by number* — tickets, documents and code comments say "K5" with no link — so it is not a page anyone navigates, and both ways of splitting it under a gate cost more than they pay: by workstream, WS2 alone is 8,732 of its 13,697 words and would need re-splitting by sub-area every few weeks; by K-number range, mechanical and stable, every "K5" citation in the repository then needs a lookup table. Recorded as an accepted-tradeoff `NOTE:` on the register's row of the *What is deliberately outside every set* table in `tools/docs-size-check/README.md`, with the revisit condition: split by K-number range, the index carrying the ranges, if it passes about 25,000 words or if anyone starts reading it front to back.

**No stub sections in the plan.** Nothing linked `#known-defects` or `#appendix-a-spike-results`, and the one inbound `#appendix-b-inventory` link was repointed, so a stub would serve no reader; the owner declined the stub shape. What the plan gained instead is a bullet at the end of *How to use this document* naming the three pages and saying they used to be sections of it, so a reader who remembers a section finds it.

**The repo-wide scan ignores an occurrence inside a backquoted code span.** The ticket driving the split *quotes* the retired anchors as the strings it is searching for, and so do `tools/docs-split-plan/README.md` and the script's own source (excluded outright, being the one file that must name the retired anchors in order to check that nothing else does). So the scan fails on an occurrence a reader could follow — a Markdown link, or a ticket's `architecture:` header, neither of which is ever backquoted — and merely counts one inside backticks. The backtick test is an odd count of backticks before the column, deliberately rough.

### Two places the implementation departs from the plan ticket's wording

- **"Byte-identical" means after line-ending normalization to CRLF**, which is what a working copy holds. `core.autocrlf` is `true` here and `.gitattributes` sets no `text` rule for Markdown, so the plan is CRLF on disk and **LF in the index**: `git show` hands back the LF form, and a literal byte comparison against it would differ on all 965 lines and prove nothing. `decode()` normalizes and says why; a separate check reads the plan off disk and asserts it really is CRLF with no byte-order mark, so the newline choice is checked rather than assumed.
- **The scan is one `git grep`, not a read of every tracked file.** The first version read each of the 4,500 tracked files at the revision, one `git show` apiece, and was killed after two minutes. `git grep -n -I -F` does it in one call, and the four files the script is about to write stand in for their own paths, which is what keeps the scan a *pre-write* gate rather than an after-the-fact report.

## Review findings

### Verified independently, before reading the handoff's own claims

**The move is proved, and I re-proved it.** Regenerating all four files from the commit before the split (`split_plan.py --revision <split>^ --out <dir>`) and comparing with what that commit landed gives **byte-identical on all four** — the plan and the three pages. Nothing was lost, reordered or silently reworded. The `--dry-run` form and the README's two ways of finding the commit (`git log --diff-filter=A` on the register's page, and `git log --grep` on the ticket slug) were both run and both work.

**Every quoted number re-measured and exact.** 70,686 → 55,413 words; 965 → 849 lines; 13,733 / 1,302 / 400 on the three pages; 13,697 / 1,264 / 358 moved over 50 / 31 / 27 lines; 15,319 words and 21.7% cut; 48 defect rows, every one five cells; WS2's 8,732 words of the register. The plan-stage table's figures (…/70,686/55,367) were correct too — 55,367 against today's 55,413 is the 46 words the move itself added to the plan.

**No stale anchor anywhere, checked without the script's heuristic.** A repository-wide `git grep` with no exclusions for `modernization-plan.md#known-defects`, `#appendix-a`, `#appendix-b` and the bare fragment-only forms finds exactly two kinds of hit: four archived tickets in `tickets/complete/` carrying `architecture: docs/modernization-plan.md#known-defects`, which are records of what was true when they were written and are deliberately not repointed, and one comment inside `split_plan.py` itself. **No open ticket, no document, no source file.** So the scan's backtick heuristic hid nothing — that is measured, not inferred from the heuristic being reasonable.

**The accepted tradeoff's premise is true, and I counted it.** The register is cited by number with no link from nine sites outside `docs/modernization-plan/` — `src/engine/Server/Service/DataphorService.cs`, `src/windows/Dataphoria/TextEditor/ScriptExecutor.cs`, four test fixtures under `tests/`, two migration-notes pages and `docs/reference/compiler-defines.md` — and **every one of them writes "known defect K*n*" with no path and no anchor.** Not one is broken by the move, which is exactly what the "consulted by number" argument for keeping the register off the word gate rests on.

**A ticket fixing a known defect still has an anchor to name.** The `#known-defects` anchor is retired, and four archived tickets had used it. The plan and `tickets/rules/10-dataphor.md` both already say to anchor at the plan section the ticket serves, and the plan says each known defect is fixed inside the named work item — so a K-defect ticket anchors at its workstream, and the register page is a valid `architecture:` value in its own right. Nothing to add; the four archived tickets were arguably already off-convention.

**Source hygiene.** All four files are UTF-8 with no byte-order mark and CRLF throughout, each ending in exactly one terminator, matching what the plan on disk is. The new pages carry no same-document fragment link at all, so no anchor in the moved text can have been left pointing one folder up by accident. The three index entries no check catches were read by hand and are right: `docs/README.md` (three sub-bullets in the shape the Migration notes bullet uses), `docs/contributing/writing-docs.md`, `AGENTS.md`. `docs/reference/compiler-defines.md:8`, the one inbound anchored link that ever existed, resolves.

### Found and fixed in this pass (1, minor)

1. **An unmeasurable magnitude in the new tripwire.** The `NOTE:` added to `tools/docs-link-check/README.md` quoted "a sweep of all 542 pages under docs/ on 2026-12-01 found zero that nothing links" — measured with a throwaway script that no longer exists, so nothing in the tree reproduced it, which the handoff flagged itself. I re-measured it (**542 pages, 0 reachable from nothing**, confirming the figure) and rewrote the clause to state the method in one line: collect every `.md` under `docs/`, collect every relative link target in all of them, subtract. The figure now has a way to be re-taken, which is what the project's "no unmeasured magnitudes" rule asks for, and the trip condition is unchanged.

### Major findings: none

The reason is specific. The two things that could have been class-level defects here are closed by construction rather than by inspection: text lost or reworded in the move is caught by the reversible-transform check, which refuses to write rather than guessing (rung 2, already built), and a reference left pointing at a retired anchor is caught by a pre-write repository-wide scan whose result I reproduced by hand with no exclusions at all (rung 3, already built). What is left is prose and placement, with no class behind it.

### Tripwires

- **Nothing gates a page's reachability.** `tools/docs-link-check/check_links.py` reports a link that points at nothing and never a page that nothing points at, so a new page under `docs/` is reachable only because whoever added it indexed it. Already parked by the implementer as a `NOTE:` in `tools/docs-link-check/README.md`, with its figure made reproducible above. **I considered escalating this to a `debt-` ticket** — "every page under `docs/` is reachable from `docs/README.md`" is a nameable rung-3 invariant and the check is maybe twenty lines beside a parser that already reads every link on every page — and decided against it: there are zero orphans in 542 pages across two documentation splits, so this is genuinely "fine now, work only if someone forgets", which is the definition of a tripwire rather than a latent defect. The condition already written down (the first orphan, or a second page set growing its own one-off reachability check) is the right trigger, and it is the one to act on rather than re-deciding this.

### Considered and left as landed

- **WS8's *Target tree* block in the plan does not list `modernization-plan/`.** Checked and deliberately not edited: that block is the shape WS8 was designed against in November 2026, not a live inventory — it already omits `coverage-report.md`, `perf-baseline.md` and `migration-notes/`. `docs/README.md` is the maintained index and `docs/contributing/writing-docs.md` is the maintained answer to "where does a new page go", and both were updated correctly. Adding one folder to a design-time snapshot would imply it is kept current when it is not.
- **The WS12 work item `hygiene-remove-net-spike`** still says it will delete "the references to it in `AGENTS.md`, Appendix A and the WS1 notes". The appendix kept its name, so the wording reads correctly; whoever works it edits `docs/modernization-plan/appendix-a-spike-results.md`, which `docs/README.md` and the plan's *How to use this document* both point at. Rewording a work item for a file move is churn.
- **`docs/modernization-plan/` has no `README.md`.** This mirrors `docs/migration-notes/`, which has none either and is indexed from its parent page; the three pages are indexed from `docs/README.md` and from the plan, and the link check sees all three.
- **The tool folder for a one-time move stays.** Same reason the migration-notes split's review accepted `split_record.py`: the committed script with a recipe is what makes the move re-verifiable by the next person instead of trusted, and I used that recipe in this review to prove the move in under a minute. That is the folder paying for itself once already.
- **The backtick heuristic in the scan stays as written.** It is rough by design and documented as such, and the hand grep above shows it suppressed nothing real.
- **The register's accepted-tradeoff `NOTE:` stands**, including its home in a long *Why it is outside* table cell. Its revisit conditions (about 25,000 words, or anyone reading it front to back) have not tripped — it is at 13,733 — and the premise it rests on was re-counted above. The cell is long for a table, but it is the record of a decision in the one table a reviewer of the word gate actually reads.
- **The reference counts in the handoff do not reproduce, benignly.** It reports 119 references over 102 files after the move; the scan today says **132 over 104, 91 anchored**. The two extra files are `tools/docs-split-plan/README.md` and the handoff ticket itself, both written *after* the script's last run and both quoting the plan heavily (six references each). The counts are informational — the gate they accompany is "nothing points at a moved anchor", which I verified independently rather than through the count.

### Noticed outside this diff, not filed

`python tools/docs-migration-notes/check_notes.py` is not run by any workflow, so a gate the project rules require an agent to run after every migration-notes edit is never double-checked by CI. Already owned by `tickets/backlog/debt-tool-tests-not-run-by-ci`, which names that tool's gate half explicitly; nothing added.

### Tests

**None added, and none owed.** No subsystem's behaviour changes: this moves Markdown and repoints links. The implementer added none, which was right — `split_plan.py` refuses to write when a check fails, and that refusal *is* the test, sitting alongside the three documentation gates and the re-verification diff; a unit test wrapped around a one-time script would be testing a fixture. The K41 fix's proof is the five-cell assertion over all 48 rows, which I re-ran. My own fix is one sentence of prose in a README. `tools/docs-split-plan/` has no test file, so it adds no arm to `debt-tool-tests-not-run-by-ci`.

### What was run

The diff touches no C# or D4 file, no project or props file, and no coverage manifest, so the "one ring wider" rule resolves to the documentation tooling's own suites plus all three gates — there is no engine area whose neighbouring fixtures a regression could show up in. All clean:

```
python tools/docs-link-check/check_links.py docs             542 files, 3954 links, 0 errors, 0 pending, 17 external
python tools/docs-size-check/check_size.py                   42 files checked, 0 over the limit, 0 excepted
python tools/docs-migration-notes/check_notes.py             243 entries on 18 pages, 0 errors
python -m unittest discover -s tools/docs-link-check         OK (14)
python -m unittest discover -s tools/docs-size-check         OK (9)
python -m unittest discover -s tools/docs-migration-notes    OK (9)
split_plan.py --revision <split>^ --out <dir> ; compare      byte-identical on all four files
split_plan.py --revision <split>^ --dry-run                  checked, wrote nothing
dotnet build Dataphor.slnx                                   0 errors, 204 pre-existing warnings, 34 s
```

Built because the project's rule is unconditional; the warning count matches the implement stage exactly, and no compiled file is in the diff. No pre-existing test failure surfaced, so nothing was written to `tickets/.pre-existing-error.md`. No log or artifact was left in the tree — the regeneration output and the orphan measurement were written to the session scratchpad.
