description: The third of the six chunks the test suite is now run in was taking about six minutes, so it was cut in two; the instructions that list the chunks were updated to match, the two new chunks were timed, and the review corrected four inaccurate sentences and one count the first pass missed.
architecture: docs/modernization-plan.md#ws3-test-suite
files: AGENTS.md, docs/coverage-report.md, docs/contributing/build-and-test.md, tools/coverage-report/README.md, tests/UI.Tests/UI.Tests.csproj
----
# Split suite part three at `Ca` - complete

Documentation only, in both stages. No file under `src/` changed; the only file under `tests/` that changed is a comment in `tests/UI.Tests/UI.Tests.csproj`.

## What landed

`ticket(implement): debt-split-suite-part-three` replaced the single third command of AGENTS.md's *Agents run the suite in parts* - the one that ran every fixture class starting with `C` except `CoverageScripts` - with two, so the suite is run in six parts rather than five:

```
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.Ca'"
dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.C(?!a)' && class != Alphora.Dataphor.DAE.Server.Tests.CoverageScripts"
```

The `Ca` side is the three `Catalog*` fixtures (134 cases); the other side is everything else beginning with `C` (152 cases, one of them skipped). It also rewrote the paragraph that explains why the filters partition the suite, updated the mirrors of the part list in `docs/coverage-report.md` and `tools/coverage-report/README.md`, and dropped a now-wrong part count from the comment in `tests/UI.Tests/UI.Tests.csproj`.

The review pass corrected the new prose in five places and added one instruction; all of it is in `AGENTS.md` except the count in `docs/contributing/build-and-test.md`. No behaviour of the code or the tests changed in either stage, and the part commands themselves are unchanged from the implement stage.

## Why the cut was wanted

The threshold AGENTS.md names is about 6 minutes per part, because the ticket runner kills an agent that prints nothing for 10 minutes. The undivided `C` part had reached 5 m 55 s on the slow development machine, so it was one fixture away from costing a ticket. The two halves are 2 m 15 s and 3 m 46 s at best of two rounds, which puts the whole set back under 4 minutes.

## Review findings

**Checked by reading, and found correct.** That the six filters partition the suite: the test project has a single namespace, `Alphora.Dataphor.DAE.Server.Tests`, so every class's reported name is that namespace followed by the class name, and enumerating all 120-odd type declarations under `tests/DAE.Server.Tests` shows each one is matched by exactly one part - `Ca` holds precisely the three `Catalog*` fixtures, and `CoverageScripts` begins `Co`, so it lands in the `C(?!a)` part where the `class !=` clause removes it. That the `(?!a)` lookahead works in an NUnit `class =~` filter: both commands were run as AGENTS.md writes them, from Bash, with that quoting. That CI really is the backstop the paragraph leans on: `.github/workflows/build.yml` runs `dotnet test Dataphor.slnx` in Debug and Release on every push.

**Checked by running.** `dotnet build Dataphor.slnx`: 0 errors, 204 warnings. The `Ca` part: 134 passed, 0 skipped, 2 m 15 s. The `C(?!a)` part: 151 passed, 1 skipped (`Exceptions`), 3 m 46 s. Together 285 passed and 1 skipped - the same 286 cases the undivided part ran at `3786057d`, which is what shows the two halves cover the same set with neither overlap nor gap. That comparison is sound at this commit because `git diff 3786057d..HEAD` touches no source or test code at all: only documents and two comments. Both runs were faster than the implement stage's single round, so AGENTS.md now records the pair as best of two rounds rather than as one measurement, which is what the same paragraph tells a reader to do.

**Minor findings, all fixed in this pass.** Five of them, four in sentences the implement stage wrote:

- The sketch of a possible future cut named `ClientStackTestFixture` as one of the `Cl` fixtures it would move. That class is **abstract**: NUnit creates no fixture for it and every test it carries is reported under the derived class that inherits it, all of which begin `E` or `R` and run in other parts. The sentence now names the seven `Cli*` fixtures only, and says why the abstract one is not among them.
- "No next cut is chosen, because the largest parts are now about 4 minutes" claimed more headroom than the same paragraph's own variance figures support: the two coverage parts are the ones that have actually been measured over 6 minutes (the first reached 6 m 35 s on 2026-11-21). The sentence now says so and points the next cut there rather than at the `C(?!a)` fixtures.
- The caution drawn from the cut - the three `Catalog*` fixtures were predicted at 140 s of the part's 224 s and measured 135 s of 378 s - did not say which of the two numbers moved. The fixture estimate was nearly right; the part around it had grown by two thirds in test time between the prediction and the cut. The sentence now says that and draws the usable instruction: re-measure a part before cutting it, instead of trusting a share worked out when it was smaller.
- `docs/contributing/build-and-test.md` still said "AGENTS.md carries a set of five such commands". That is a fourth mirror of the count, and the implement stage updated only three. Now six.
- `AGENTS.md` still said "the six-part agent split below" in its Windows user-interface tests paragraph, 20 lines above the list. The implement stage deliberately dropped that count from the duplicate of the same sentence in `tests/UI.Tests/UI.Tests.csproj`, so that the next cut would not leave it stale - the same argument applies here, and the count is now dropped in both.

**One instruction added, which is the review's main contribution.** The count of parts is stated in four files and the commands themselves in two, and this ticket is the evidence that the duplication goes stale: the first pass missed one of the four. Rather than file that as debt, the splitting instruction in AGENTS.md now names the three other files a cut has to visit and what each of them says - the reproduce fence and results directories in `docs/coverage-report.md`, the two counts and the megabyte estimate that multiplies by one of them in `tools/coverage-report/README.md`, and the count of commands in `docs/contributing/build-and-test.md`. De-duplicating instead was considered and rejected: one of those counts feeds an arithmetic estimate and cannot simply be replaced by a reference.

**Major findings: none.** The change adds no code path, no resource, no error path and no type, so the aspect angles that usually carry major findings - cleanup, error handling, type safety, performance - have no surface here. The one property with real consequence, that the parts partition the suite, is verified above both by construction and by case count.

**Tripwires parked: none.** The one conditional concern this ticket could have left - that the part list is mirrored in several files and will go stale again - was resolved in place by naming the mirrors in the instruction, so there is nothing conditional left to record.

**Accepted tradeoffs met at the sites touched: none.** No `NOTE:` comment in any file this ticket changed bears on the part split.

**No test was added, and none should be.** The project's testing rule asks for a characterization test from a ticket that ports, re-hosts or changes the behaviour of a subsystem, and for a reproduction from a bug fix; this ticket does neither - it changes instructions and re-measures. The partition property holds *by construction* over all possible class names, not empirically, so a test of it could only restate the regexes, and the commands it would have to read live in a Markdown document. CI runs the whole suite on every push regardless of how an agent slices it locally, so a mistake in these filters costs a local run false confidence and never costs coverage.

**Document checks.** `python tools/docs-size-check/check_size.py` (42 files, 0 over the limit) and `python tools/docs-migration-notes/check_notes.py` (247 entries on 18 pages, 0 errors) both pass. No migration note was added or owed: nothing an application, a deployment script or a C# extension could notice changed - the only edit outside a document is comment text in a test project file, and no MSBuild element, assembly name, namespace, file format, error code, contract or default moved.

## Tests run, and why that set

Per the project's review rule, the implement stage's targeted set rerun and then one ring wider. The targeted set here is the two new part commands, which are the whole of what the change defines; one ring wider would be the neighbouring parts, and those are the right thing *not* to run: parts 1a, 1b and the two coverage parts are byte-identical to what they were before this ticket, and the case-count arithmetic against the undivided part's recorded total already proves the only property the change could have broken. Roughly 6 minutes of test time and 50 seconds of build.

## Caveat recorded at the time, now settled

The implement stage noted that another session was running the *old* part-three command while this ticket started, and that a `dotnet build` had overwritten `Alphora.Dataphor.DAE.dll` underneath it - so an odd part-three failure reported by another session around 2026-12-01 17:51-17:57 local would be that, not this change. The review's own build and both runs were clean, with no file lock and no warning of a held assembly, so nothing further came of it.
