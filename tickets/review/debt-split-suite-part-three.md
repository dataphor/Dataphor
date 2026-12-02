description: The third of the six chunks the test suite is now run in was taking about six minutes, so it was cut in two; the instructions that list the chunks were updated to match and the two new chunks were timed.
architecture: docs/modernization-plan.md#ws3-test-suite
files: AGENTS.md, docs/coverage-report.md, tools/coverage-report/README.md, tests/UI.Tests/UI.Tests.csproj
----
# Split suite part three at `Ca` - review handoff

Documentation only. No file under `src/` changed; the one file under `tests/` that changed is a comment in `tests/UI.Tests/UI.Tests.csproj` (see below).

## What changed

**`AGENTS.md`, *Agents run the suite in parts*.** The old third command (`class =~ '…\.C' && class != …CoverageScripts`) is replaced by two:

```
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.Ca'"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.C(?!a)' && class != Alphora.Dataphor.DAE.Server.Tests.CoverageScripts"
```

so the list is six commands rather than five. The paragraph under the fence was rewritten in four places: "the first three are the NUnit fixtures" -> "the first four … with the `C` classes split again at `Ca`"; the measurement sentence (new figures below); the partition argument, which now reads `Ca` / `C` followed by anything other than `a` / `A`, `B`, `D`-`N` / outside `A`-`N`, and says where `CoverageScripts` falls now (it starts `Co`, so it is in the `C(?!a)` part, where the `class !=` clause excludes it); and the closing "next cut" sentence.

**The "next cut" sentence no longer names a pre-chosen cut.** The largest parts are now about 4 minutes - the `C(?!a)` fixtures and the second coverage part - so nothing is near the 6-minute threshold. The sentence now says that, sketches the obvious shape of a future cut for the `C(?!a)` part (the `Cl` fixtures, which are the seven `Cli*` plus `ClientStackTestFixture`, against `C` followed by neither `a` nor `l`), and says explicitly that which side carries the time has **not** been measured - with the `Ca` cut itself as the caution: the three `Catalog*` fixtures were predicted at 140 s of that part's 224 s of test time and turned out to be 135 s of 378 s. Reviewers: that is the one judgement call in this ticket. The ticket permitted either re-stating the next cut or dropping it; dropping the pre-chosen cut was chosen because any balance claim would have been unmeasured.

**Mirrors of the part list.** `docs/coverage-report.md`'s reproduce fence now has `part1c` (the `Ca` filter) and `part1d` (the `C(?!a)` filter, collector arguments before the `--` as before), and its line 16 note now says the first part is split four ways for six parts rather than three ways for five. `tools/coverage-report/README.md` says "six parts" in two places, and its Cobertura-size estimate went from "about 120 MB over the five parts" to "about 144 MB over the six parts" (24 MB per part x 6). `tickets/rules/10-dataphor.md` names the AGENTS.md section but states no count, so it needed no edit.

**One stale count outside the part list.** `AGENTS.md` line 95 (Windows user-interface tests) said "the five-part agent split below"; it now says six-part. The same sentence is duplicated as a comment in `tests/UI.Tests/UI.Tests.csproj`, where the number was dropped rather than bumped ("AGENTS.md's agent test split routes …") so that the next cut does not leave it stale again. Comment text only - no MSBuild element changed, and the file's BOM, CRLF endings and indentation are unchanged.

## Measurements

`dotnet build Dataphor.slnx`: 0 errors, 258 warnings. Then each new command once, in the foreground, on the slow development machine (Debug):

| Command | Wall clock | Reported | Cases |
| --- | --- | --- | --- |
| `…\.Ca` | 2 m 22 s | 2 m 15 s | 134 passed, 0 skipped |
| `…\.C(?!a)` + `CoverageScripts` exclusion | 4 m 07 s | 4 m 03 s | 151 passed, 1 skipped (`Exceptions`) |

Together: **285 passed, 1 skipped** - exactly the count the undivided part three ran at `3786057d` (285 passed, 1 skipped, 5 m 55 s), which is the check the ticket asked for that the two halves cover the same set with no overlap and no gap. The `Ca` half is 134 of those cases, so the three `Catalog*` fixtures are a smaller share of the part than AGENTS.md predicted; both figures are recorded in AGENTS.md as single runs with the date, not as best-of-two.

Timings caveat worth knowing: another session was running the *old* part-three command concurrently when this ticket started (`dotnet build` warned that `testhost` held `Alphora.Dataphor.DAE.dll`, with 0 errors after the retry). Both measurements above were taken after that process exited, so neither overlapped it, but the build did overwrite the assembly under that run - if a concurrent session reports an odd part-three failure around 2026-12-01 17:51-17:57 local, that is the likely cause and not this change.

## What a reviewer should check

- The two new filters still **partition**: run both and confirm 134 + 151 passed / 1 skipped, and that no coverage-script case appears in either (the `C(?!a)` part reports ~152 cases, not ~270).
- The `(?!a)` lookahead is load-bearing and NUnit-specific. It is the same construct the two coverage-script filters already use (`(?!Script$)`), and it was run as written above, from Bash, with the quoting exactly as AGENTS.md now shows. A class named exactly `C` would match `C(?!a)` (the lookahead succeeds at end of name) and not `Ca`; the partition argument now says so, but no such class exists to test it with.
- The partition sentence is the piece most likely to be subtly wrong on a re-read: check it against the six fence commands line by line.
- No test was added. This ticket changes no product or test code - it edits instructions and re-measures - so there is nothing for a characterization test to pin. The property that matters (the parts partition the suite) is checked by the case-count arithmetic above, and by CI, which runs the whole suite on every push regardless of how agents slice it locally.

## Tests run

Per the project rule for implement stages, the targeted set is the tests the change concerns - the two new part commands themselves, run once each as recorded above. Nothing else in the suite is reachable from a documentation edit; no `src/` or `tests/` code changed, so no fixture or coverage script could regress. `python tools/docs-size-check/check_size.py` (42 files, 0 over the limit) and `python tools/docs-migration-notes/check_notes.py` (247 entries, 0 errors) both pass. No migration note was added: nothing an application, deployment script or C# extension could notice changed.
