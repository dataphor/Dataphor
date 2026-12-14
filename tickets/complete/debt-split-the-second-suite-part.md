description: One of the commands agents use to run part of the test suite was long enough that the ticket runner could kill it, so it was cut in two and the four documents that repeat the command list were brought up to date.
architecture: docs/modernization-plan.md#ws3-test-suite
files: AGENTS.md, docs/coverage-report.md, tools/coverage-report/README.md, docs/contributing/build-and-test.md
----
## What landed

Documentation only. No engine, library or test code changed; no `.cs`, `.d4` or project file is in the diff. The second of the six `dotnet test` commands in `AGENTS.md`'s *Agents run the suite in parts* - the NUnit fixtures whose class name starts with `A`, `B` or `D` through `N` - had grown past the six minutes at which that same section says to cut a part. It is now two commands, `[ABD-K]` and `[L-N]`, making seven in all, and every document that states the number of commands or repeats them was updated: `AGENTS.md` (the fence, the paragraph under it, and the *Library registration corpus* note that names the part its fixture lands in), `docs/coverage-report.md` (the reproduce fence and the note above it), `tools/coverage-report/README.md` (the count in two places and the Cobertura size estimate) and `docs/contributing/build-and-test.md` (the count).

`K` stays in the first range on purpose: writing `[ABD-J]` would leave a fixture named `K...`, added later, matched by no command at all, because the whole-solution part's last clause is the negated range `[^A-N]`. Keeping the ranges contiguous preserves the property the section calls out - the filters partition the suite by construction, so a fixture added later lands in exactly one part.

## Measurements

Implement stage, Debug, `--no-build`, on the slow development machine, all three at one build of the working tree (2026-12-14):

| Command | Wall clock | Test time | Passed | Skipped |
|---|---:|---:|---:|---:|
| undivided `[ABD-N]` (baseline) | 6 m 30 s | 6 m 26 s | 460 | 76 |
| new `[ABD-K]` | 2 m 55 s | 2 m 51 s | 390 | 0 |
| new `[L-N]` | 3 m 41 s | 3 m 38 s | 70 | 76 |
| sum of the two new parts | 6 m 36 s | 6 m 29 s | **460** | **76** |

The sums match the baseline exactly, which is the one real check that the two filters still partition what the one filter covered. The extra `dotnet test` process costs about six seconds of wall clock.

Review stage re-ran the two new commands copied verbatim out of the `AGENTS.md` fence, and they reproduce: 390 passed / 0 skipped in 2 m 48 s, and 70 passed / 76 skipped in 3 m 39 s.

## Review findings

**What was checked.** The implement diff read first, then the handoff. The partition argument by inspection and by enumeration of every class name in `tests/DAE.Server.Tests` (`[ABD-K]` together with `[L-N]` is character-for-character the `[ABD-N]` it replaces; `J` and `K` both fall inside the first range; the `C` classes stay with their own two parts). The seven timing figures in the lead sentence against the order of the seven commands in the fence, and each against the measurement it cites - the plan ticket's own per-letter table for the `L` cut, and the older dated figures for the parts this ticket did not touch. Every site in the tree that states a part count or repeats a command, by grep for `ABD-N`, for `part1[a-f]`, for the forms the count is written in and for *suite in parts* across `*.md`, `*.yml` and `*.py`, excluding `tickets/` and the built copies under `artifacts/`. The `docs/coverage-report.md` reproduce fence against the `AGENTS.md` fence, filter string by filter string, including the renumbered scratch directories. The arithmetic in `tools/coverage-report/README.md` (24 MB per part over seven parts, about 168 MB). Line endings and byte-order-mark state of each file touched - all four are LF with no mark, unchanged. Applicability of the two documentation checks: `tools/docs-size-check` covers only `docs/architecture*` and `docs/migration-notes*` (read in `check_size.py`), none of which is in the diff, and no change here is one an application, deployment script or C# extension could notice, so no migration note is owed. `dotnet build Dataphor.slnx` passes, 0 errors.

**Found and fixed inline (two, both wrong figures in the rewritten paragraph).**

- *The shape recorded for the next `[L-N]` cut rested on a misattributed measurement.* The text read "the seven `Library*` fixtures were 148 s of that range's 217 s of test time". There are five `Library*` fixtures, not seven; the 148 s is the plan ticket's figure for all seven fixtures whose name begins with `L`, which also includes `LiveDeviceTest` and `LivePGSQLDeviceTest`. The count looks copied from the adjacent `Cli*` sentence, where seven is right. Since this passage exists to tell the next agent where the cut would fall, a figure attributed to the wrong set of fixtures is exactly the kind of share the same paragraph warns against trusting. Rewritten to separate the two: the seven `L` fixtures took 148 s of the range's 217 s, of which the five `Library*` ones carry nearly all - `LibraryRegistrationCorpusTest` 87 s and `LibraryAttachTest` 41 s, against 33 s for `NativeSessionKeepAliveTest`, the next slowest fixture anywhere in the range. The conclusion - cut inside `Library*`, rejected while the part is in line with the others - is unchanged and is better supported by the corrected numbers than by the old ones.
- *A stale upper bound.* "the largest parts are now about 3.5 to 4.5 minutes at best" - the 4.5 was the removed `[ABD-N]` sum. The three parts the sentence then names round to 4, 4 and 3.5 minutes in the same paragraph, so the range is 3.5 to 4. Corrected.

**Major findings: none, so no tickets filed.** The diff is four Markdown files with no code site behind it, and nothing in it names a class-level invariant or a defect; the two errors above are both a single wrong figure with a one-clause fix, which is a minor finding by disposition.

**Tripwires: none recorded.** Nothing here is conditional on a future event - the one forward-looking passage, *No next cut is chosen*, is itself the standing tripwire for this subject and already lives in the document, and this ticket's work was to bring it up to date.

**The handoff's own flagged gaps, reviewed.**

- *`ABD-N` still appears twice in `AGENTS.md`.* Agreed with the implementer, and left alone. Both are on the one paragraph line and both are deliberate history - the undivided part's 6 m 26 s named as the baseline the split was checked against, and the `L` cut named beside the `Ca` cut as a worked example - mirroring how the `Ca` cut's own history is recorded two clauses away. Dropping them would satisfy the plan ticket's grep at the cost of the reader no longer being able to see what the split was checked against. No stale command or filter remains anywhere.
- *Each new part measured once, not best-of-two.* Accepted. The lead sentence says "at best" of all seven figures while two of them are single runs, but the parenthesis immediately states the measurement date and that those two were measured once, and the paragraph's own variance warning covers the rest. The review's re-run came within 3 s of each figure, which is as good as a second round would have been.
- *The halves are not equal* (2 m 51 s against 3 m 38 s). Accepted: no finer first-letter cut exists, the plan ticket measured every alternative, and the next cut's shape is recorded in the document rather than acted on.

**Tests: none added, and none owed.** The project's testing rule asks for a characterization test from a ticket that ports, re-hosts or changes the behaviour of a subsystem; this ticket changes prose and filter strings in four Markdown documents and no behaviour. The only assertable claim - that the two filters cover what the one filter covered - is established by the passed and skipped counts above, which the review reproduced, and has no automatable form short of a test that runs the suite twice.

**Test runs.** Build, then the two new part commands copied out of the `AGENTS.md` fence, once, about 6.5 minutes. That is the review ring for this change: the diff's only functional content is those two filter strings, and running them verbatim from the document is what checks both that the strings are right as written and that the recorded counts hold at the review commit. The other five parts were not run - none of their filters changed, and the `[ABD-K]` and `[L-N]` pair together covers every test the changed filters touch. No failures.
