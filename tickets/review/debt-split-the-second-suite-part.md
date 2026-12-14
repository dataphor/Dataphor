description: One of the commands agents use to run part of the test suite was long enough that the ticket runner could kill it, so it was cut in two and the four documents that repeat the command list were brought up to date.
architecture: docs/modernization-plan.md#ws3-test-suite
files: AGENTS.md, docs/coverage-report.md, tools/coverage-report/README.md, docs/contributing/build-and-test.md
difficulty: easy
----
## What landed

Documentation only. No engine, library or test code changed; no `.cs`, `.d4` or project file is in the diff. The second of the six `dotnet test` commands in `AGENTS.md`'s *Agents run the suite in parts* - the NUnit fixtures whose class name starts with `A`, `B` or `D` through `N` - had grown past the six minutes at which that same section says to cut a part. It is now two commands, `[ABD-K]` and `[L-N]`, making seven in all, and every document that states the number of commands or repeats them was updated.

`K` stays in the first range on purpose: writing `[ABD-J]` would leave a fixture named `K...`, added later, matched by no command at all, because the whole-solution part's last clause is the negated range `[^A-N]`. Keeping the ranges contiguous preserves the property the section calls out - the filters partition the suite by construction, so a fixture added later lands in exactly one part.

## Measurements taken for this ticket

Debug, `--no-build`, on the slow development machine, all three at the same build of the working tree (2026-12-14):

| Command | Wall clock | Test time | Passed | Skipped |
|---|---:|---:|---:|---:|
| undivided `[ABD-N]` (baseline) | 6 m 30 s | 6 m 26 s | 460 | 76 |
| new `[ABD-K]` | 2 m 55 s | 2 m 51 s | 390 | 0 |
| new `[L-N]` | 3 m 41 s | 3 m 38 s | 70 | 76 |
| sum of the two new parts | 6 m 36 s | 6 m 29 s | **460** | **76** |

The sums match the baseline exactly, which is the ticket's one real check that the two filters still partition what the one filter covered. The figures match the plan ticket's own table (measured at `6f9d1d99`) to within a second or two, so no fixture landed in between. The extra `dotnet test` process costs about six seconds of wall clock.

## Tests

None added. This ticket changes prose and filter strings in four Markdown documents; there is no behaviour to characterize and nothing a test could assert that the measurement runs above do not already establish. The three runs in the table **are** the ticket's targeted tests, as its TODO specified; no other part of the suite was run, per the per-stage testing rule.

## What a reviewer should check

- **The two filters still cover the old one.** Re-run the three commands if you want it confirmed at the review commit, but one of the two new parts plus the baseline is enough to catch a gap, and the whole point of the cut is to avoid the 6 m 26 s run. The partition argument is also checkable by inspection: `[ABD-K]` ∪ `[L-N]` is character-for-character the `[ABD-N]` it replaces.
- **The fence in `AGENTS.md`** (lines 145-152): seven lines, the second changed and the third new, the other five byte-identical to before and in the same order. CRLF and no byte-order-mark state preserved in every file touched.
- **The rewritten paragraph under the fence** (`AGENTS.md:154`) is where almost all the judgement is. It now says five fixture parts rather than four, split at `Ca` and at `L`; carries seven timings with each part's measurement date and case counts (so a stale figure is still tellable from a fresh one); enumerates the seven-way partition with the two new ranges; and explains why `K` sits in the first range.
- **The *No next cut is chosen* passage**, also in that paragraph, was rewritten. Its old premise - that the `[ABD-N]` figure was a stale sum of two measurements taken three weeks apart - is gone, replaced by the measurement above. It now names the three largest parts (`C(?!a)`, the second coverage part, `[L-N]`), keeps the standing observation that only the coverage parts have actually been seen over six minutes, and records the shape of the next cut for `[L-N]`: inside `Library*`, not on the first letter, because the seven `Library*` fixtures were 148 s of that range's 217 s of test time and `LibraryRegistrationCorpusTest` alone 87 s.
- **The *Library registration corpus* note** (`AGENTS.md:138`) now says that fixture lands in the `[L-N]` part, of seven.
- **`docs/coverage-report.md`**: the note at line 16 (first part split five ways, section lists seven parts) and the reproduce fence, which gained the `[L-N]` command with collector arguments in the same shape as its neighbours and had its scratch directories renumbered `part1a`-`part1e` so the names stay in command order. `artifacts/` is git-ignored, so no checked-in path moved; the merge step is given the parent directory, so the names are cosmetic.
- **`tools/coverage-report/README.md`**: seven parts in both places, and the Cobertura estimate from about 144 MB to about 168 MB (24 MB x 7).
- **`docs/contributing/build-and-test.md`**: a set of seven such commands.

## Known gaps and deviations from the plan ticket

- **`ABD-N` still appears twice in `AGENTS.md`, and the plan ticket's final grep said it should appear nowhere outside `tickets/` and `artifacts/`.** Both occurrences are deliberate history, not stale command text: the timings parenthesis names the undivided part's 6 m 26 s as the baseline the split was checked against, and the worked-examples sentence names the `[ABD-N]` cut at `L` beside the `C` cut at `Ca`. This mirrors how the `Ca` cut's own history is recorded in the same paragraph ("the 285 passed and 1 skipped that the undivided `C` part ran at 5 m 55 s"). Call it if you disagree - the fix is to drop the two phrases, at the cost of the reader no longer being able to see what the split was checked against. No stale command or filter remains anywhere.
- **Each new part was measured once, not best-of-two.** The section's own advice is to take the best of two runs when comparing, and the baseline was also a single run. All three were taken in one session on one build, which is what makes the passed/skipped comparison sound; the timings carry the usual variance warning that paragraph already states, and the figures agree with the plan ticket's independent measurement at `6f9d1d99`.
- **The halves are not equal** - 2 m 51 s against 3 m 38 s - and no finer first-letter cut exists; the plan ticket measured every alternative and this is the best-balanced one. Balancing further means filtering on more than the first letter, which was rejected and is recorded in the document as the shape of the next cut.
- No migration note (nothing an application, deployment script or C# extension could notice) and no size check (`tools/docs-size-check` covers only `docs/architecture*` and `docs/migration-notes*`; verified in `check_size.py`). `dotnet build Dataphor.slnx` passes, 0 errors.
