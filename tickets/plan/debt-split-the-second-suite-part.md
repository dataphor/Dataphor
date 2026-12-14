description: The second of the six commands agents use to run the whole test suite now takes a little over six minutes on the slow machine, which is the point at which the project's own instructions say to split a part, because the ticket runner stops an agent whose command prints nothing for ten minutes.
architecture: docs/modernization-plan.md#ws3-test-suite
files: AGENTS.md, docs/coverage-report.md, tools/coverage-report/README.md, docs/contributing/build-and-test.md
----
## What was measured

The `[ABD-N]` part - `dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[ABD-N]'"` - on the slow machine, Debug, two board-drain runs of the full six-part set:

| Date | Commit | Wall clock | Test time | Passed | Skipped |
|---|---|---:|---:|---:|---:|
| 2026-12-14 00:00 | `301bfdcb` | 398 s | 6 m 34 s | 451 | 72 |
| 2026-12-14 09:30 | `9c2da566` | 373 s | 6 m 10 s | 458 | 74 |

The other five parts were between 138 s and 294 s on the second run (part 1 took 442 s on the first and 294 s on the second, so that one is read as noise). `AGENTS.md` (*Agents run the suite in parts*) says to split a part that grows past about six minutes, and records that this part's figure was last a sum of two measurements taken three weeks apart (3 m 01 s plus the 1 m 27 s `LibraryRegistrationCorpusTest` added on 2026-12-13); these two runs replace that estimate.

## What to do

Measure the part's fixtures (a `--logger "trx"` run of the part gives each fixture's duration) and cut it into two parts of similar time, keeping the property `AGENTS.md` states: the filters partition the suite by construction, so a fixture added later lands in exactly one part. A cut on the first letter (for example `[ABD-K]` and `[L-N]`, which puts `LibraryRegistrationCorpusTest` and `LibraryLoadingTest` on one side) is the shape the `Ca` cut used; choose the letter from the measurement, not from this example.

Then visit the three other files that state the number of parts or repeat the commands - `docs/coverage-report.md` (the reproduce fence, one results directory per part, and the note above it), `tools/coverage-report/README.md` (the count in two places and the Cobertura size estimate) and `docs/contributing/build-and-test.md` (the count of commands) - as the `Ca` cut on 2026-12-01 had to. Update the part timings and the "no next cut is chosen" paragraph in `AGENTS.md` with what was measured.

No test, engine or library change; the check is that the new set of commands runs every test once (compare the summed totals against the old part's 458 passed and 74 skipped at the same commit).
