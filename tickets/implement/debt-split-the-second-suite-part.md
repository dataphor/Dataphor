description: One of the commands agents use to run part of the test suite has grown long enough that the ticket runner could kill it, so it is cut in two and the four documents that repeat the command list are brought up to date.
architecture: docs/modernization-plan.md#ws3-test-suite
files: AGENTS.md, docs/coverage-report.md, tools/coverage-report/README.md, docs/contributing/build-and-test.md
difficulty: easy
----
## What this ticket does

`AGENTS.md` (*Agents run the suite in parts*) lists six `dotnet test` commands that together run every test in the repository once, each short enough that the ticket runner's ten-minute silence timeout cannot reach it. The second of them - the NUnit fixtures whose class name starts with `A`, `B` or `D` through `N` - has grown past the six minutes at which that same section says to cut a part. This ticket cuts it between `K` and `L`, making seven commands, and updates the four documents that state the number of commands or repeat them.

No engine, library or test code changes. The cut is entirely in the filter strings and the prose around them.

## The cut, and why this letter

Measured on the slow development machine in Debug at commit `6f9d1d99`, one run of the undivided part with `--logger "trx"`, each fixture charged with its own duration plus the gap before its first test (that gap is the fixture's one-time server setup, and the two together sum to the part's reported test time of 6 m 23 s):

| First letter | Test time | Passed | Skipped | Fixtures |
|---|---:|---:|---:|---:|
| A | 48.9 s | 55 | 0 | 9 |
| B | 3.3 s | 1 | 0 | 1 |
| D | 36.3 s | 171 | 0 | 12 |
| E | 6.4 s | 7 | 0 | 3 |
| F | 16.3 s | 108 | 0 | 4 |
| G | 3.2 s | 3 | 0 | 1 |
| H | 29.2 s | 22 | 0 | 7 |
| I | 19.3 s | 20 | 0 | 6 |
| J | 3.9 s | 3 | 0 | 1 |
| L | 148.3 s | 45 | 37 | 7 |
| M | 21.2 s | 20 | 39 | 8 |
| N | 47.2 s | 5 | 0 | 2 |

No fixture starts with `C` (the two `C` parts already carry those) or with `K` (no fixture has ever started with `K`). Cutting between `K` and `L` is the best-balanced cut available on the first letter: 166.9 s against 216.7 s. Every other first-letter cut is worse - between `I` and `J` gives 163.0 s against 220.6 s, between `L` and `M` gives 315.2 s against 68.4 s.

So the new pair is `[ABD-K]` and `[L-N]`, and both were run at the same commit to confirm the split:

| Command | Wall clock | Test time | Passed | Skipped |
|---|---:|---:|---:|---:|
| `[ABD-K]` | 173 s | 2 m 50 s | 390 | 0 |
| `[L-N]` | 219 s | 3 m 35 s | 70 | 76 |
| **sum** | 392 s | 6 m 25 s | **460** | **76** |
| undivided `[ABD-N]`, same commit | 387 s | 6 m 23 s | **460** | **76** |

The totals match exactly, which is the check that the two filters still partition what the one filter covered. The extra `dotnet test` process costs about five seconds.

**`K` stays in the first range on purpose.** Writing `[ABD-J]` instead would leave a fixture named `K...`, added later, matched by no command at all: the first part's last clause is the negated range `[^A-N]`, so it would not catch a `K` class either. Keeping the two ranges contiguous - `A`, `B`, `D`-`K` and `L`-`N` - preserves the property the section calls out, that the filters partition the suite by construction and a fixture added later lands in exactly one part.

**The halves are not equal, and no finer first-letter cut exists.** `[L-N]` carries the three slowest fixtures in the part - `LibraryRegistrationCorpusTest` (87 s), `LibraryAttachTest` (41 s) and `NativeSessionKeepAliveTest` (33 s). Balancing further would mean filtering on more than the first letter (`Library[A-Q]` against the rest), which costs the one-letter rule that makes the set readable and checkable, for a part that is already in line with the others (2 m 15 s to 3 m 48 s) and well under the six-minute threshold. Rejected; recorded instead as the shape of the next cut, should `[L-N]` ever cross six minutes.

## The seven commands

```
dotnet test Dataphor.slnx --no-build -- "NUnit.Where=class !~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.' || class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[^A-N]'"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[ABD-K]'"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[L-N]'"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.Ca'"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.C(?!a)' && class != Alphora.Dataphor.DAE.Server.Tests.CoverageScripts"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=test =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.CoverageScripts\.(Script\.)?(?!Script$)[A-Ra-r]'"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=test =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.CoverageScripts\.(Script\.)?(?!Script$)[^A-Ra-r]'"
```

Only the second line changes and the third is new; the other five are the lines already in `AGENTS.md`, in the same order.

## Every site that states the count or repeats a command

Found by grepping the tree for `ABD-N` and for the forms the count is written in; `artifacts/` holds built copies of the installed guides and is not a source site. There are five inside `AGENTS.md` and one each in three other documents - the `Ca` cut on 2026-12-01 missed the three other documents on its first pass, which is why that paragraph names them.

- `AGENTS.md:138` - the *Library registration corpus* layer note says that fixture "lands in the `[ABD-N]` part of the six part commands below". It now lands in the `[L-N]` part, of seven.
- `AGENTS.md:142` - "run these six commands".
- `AGENTS.md:145-151` - the fence itself.
- `AGENTS.md:153` - the paragraph under it, in several places: "The first four are the NUnit fixtures ... with the `C` classes split again at `Ca`" (five now, split at `Ca` and at `L`); the timings sentence ("the six took about 3, 3, 2.5, 4, 3.5 and 4 minutes at best", with the per-part measurement notes); "The six filters **partition the suite by construction**" and the enumeration inside it, which ends "or with one of `A`, `B`, `D`-`N`"; and the closing **No next cut is chosen** passage, whose whole premise is the `[ABD-N]` figure being a stale sum of two measurements taken three weeks apart.
- `docs/coverage-report.md:16` - "that section now splits the first of them four ways, so it lists six parts rather than three".
- `docs/coverage-report.md:34-39` - the reproduce fence, one `--results-directory` per part.
- `tools/coverage-report/README.md:33` - "roughly 24 MB per part - about 144 MB over the six parts the root `AGENTS.md` lists today"; 24 MB times 7 is about 168 MB.
- `tools/coverage-report/README.md:62` - "The suite is run in parts (six today, listed in the root `AGENTS.md`)".
- `docs/contributing/build-and-test.md:35` - "AGENTS.md carries a set of six such commands".

None of these four files is gated by `tools/docs-size-check` (it covers only `docs/architecture*` and `docs/migration-notes*`), so no size check is needed. No migration note either: nothing an application, a deployment script or a C# extension could notice changes.

## Coverage result directories

The reproduce fence in `docs/coverage-report.md` names one scratch directory per part - `part1a`, `part1b`, `part1c`, `part1d`, `part2`, `part3` - and those names appear nowhere else in the tree (the merge step is given the parent directory `artifacts/coverage`, so the tool reads whatever is under it and the names are cosmetic). Renumber to `part1a` through `part1e` so the names stay in command order, rather than appending a suffix to `part1b` and leaving the sequence out of order. `artifacts/` is git-ignored, so no checked-in path moves.

## Edge cases & interactions

- **A future `K...` fixture.** Covered by keeping `K` in the first range, as above; verified by inspection of the two character classes - their union, `[ABD-K]` plus `[L-N]`, is exactly the `[ABD-N]` they replace.
- **A lower-case or underscore-led class name, a new namespace, a new test project.** Unchanged: the first command still runs the whole solution and its last clause is still the negated range `[^A-N]`. Verified by inspection - neither new filter touches that command.
- **The `C` parts.** `C` is in neither new range, so the `Ca` and `C(?!a)` commands and `CoverageScripts`' exclusion from them are untouched. Verified by inspection.
- **The statement-change check.** `StatementChangeCheckSetUp` brackets whatever a filter selected, so each new part carries it, and a part that fails it still prints "Passed!" - read the exit code. Both runs above exited 0. Nothing to do; named here so the next reader of a part's output is not surprised.
- **Partition holds empirically.** Verified by the counts: 390 + 70 passed and 0 + 76 skipped against the undivided part's 460 and 76 at the same commit. This is the ticket's one real check, and it is the implementer's job to repeat it at whatever commit the work lands on, because a fixture added in between moves the numbers.
- **The count statements drifting apart again.** Verified by grep after the edits: `grep -rn "ABD-N" --include=*.md --include=*.py .` outside `tickets/` and `artifacts/` must come back empty, and no document outside `tickets/` may still say six parts or six commands of the suite.

## TODO

- Build: `dotnet build Dataphor.slnx`.
- Run the undivided part once at the working commit to get the baseline the split is checked against: `dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[ABD-N]'"`. Expect 460 passed and 76 skipped unless a fixture has landed since `6f9d1d99`; if the numbers differ, use what you measured, not the table above.
- Run the two new parts and record each one's wall clock, test time, passed and skipped: the `[ABD-K]` and `[L-N]` commands from the fence above. These are this ticket's targeted tests - do not run the other five parts, and do not run the suite as a whole.
- Confirm the sums of passed and skipped over the two new parts equal the baseline run's. If they do not, the filters do not partition the part and the cut is wrong - stop and work out which classes fell through before editing any document.
- Edit the `AGENTS.md` fence to the seven commands above, and the sentence introducing it from six commands to seven.
- Update the `AGENTS.md` paragraph under the fence: five fixture parts rather than four, split at `Ca` and at `L`; the timings sentence with the two new figures (and keep each part's measurement date and case counts, which is what lets the next reader tell a stale figure from a fresh one); the partition enumeration, so the clause reading "or with one of `A`, `B`, `D`-`N`" becomes the two new ranges; and the seven filters rather than six.
- Rewrite the **No next cut is chosen** passage in that paragraph. It currently rests on the `[ABD-N]` figure being a sum of two measurements rather than one run, which this ticket replaces with a measurement; say instead what the largest parts now are, keep the existing observation that the coverage parts are the ones actually seen over six minutes, and record the next cut's shape for the new `[L-N]` part: if it crosses six minutes, the cut is inside `Library*`, because `LibraryRegistrationCorpusTest` alone was 87 s of its 216 s when it was made.
- Update the *Library registration corpus* note at `AGENTS.md:138`: that fixture lands in the `[L-N]` part, of seven.
- Extend the "Three other files state the number of parts" sentence in that paragraph to say that `AGENTS.md` itself also names the part a fixture lands in, where that fixture is described - the layer note above is the instance, and it is the site a cut is likeliest to miss next time.
- Update `docs/coverage-report.md`: the note at line 16 (the first part is now split five ways and the section lists seven parts), and the reproduce fence - add the `[L-N]` command with the collector arguments in the same shape as its neighbours, and renumber the result directories `part1a` through `part1e`.
- Update `tools/coverage-report/README.md`: seven parts in both places, and the Cobertura estimate from about 144 MB to about 168 MB.
- Update `docs/contributing/build-and-test.md`: a set of seven such commands.
- Re-grep to confirm no site was missed: `ABD-N` must appear nowhere outside `tickets/` and `artifacts/`, and no tracked document outside `tickets/` may still state six parts or six commands for the suite.
