description: A new test reads every picture and every string packaged inside the third-party libraries this product ships, so the next one that cannot be read on a modern .NET is caught by a test run rather than by a program that will not start.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/ThirdPartyResourceTest.cs, tests/TestFixtures/TestFixtureEnvironment.cs, docs/architecture/third-party-code/resource-guard.md, docs/architecture/third-party-code.md, docs/README.md, AGENTS.md
difficulty: medium
----
# Review: the guard on third-party resources

## What landed

**`tests/UI.Tests/ThirdPartyResourceTest.cs`** (new, namespace `Alphora.Dataphor.UI.Tests`, plain `[TestFixture]`, two cases). It sweeps every `.dll` and `.exe` in the runtime layout's `bin/` and `Libraries/`, at any depth, that this repository did not build, loads each and reads every entry of every resource set in it. The subject is chosen **by exclusion**: everything managed is swept unless one of two records the build already writes says we produced it - a `project`-type entry's `runtime`/`runtimeTargets` assets in a `bin/*.deps.json`, or the `-` owner of a `file` line of `artifacts/layout/<configuration>-shipped-packages.txt`. A `reference`-type entry is evidence of neither kind, which is what makes a returning loose `<Reference>` swept by default rather than trusted.

**`tests/TestFixtures/TestFixtureEnvironment.cs`** gains one property, `ShippedPackagesManifestPath`, beside `BinDirectory`: the manifest the layout writes beside itself. `LayoutDirectory` ends with a separator, so the leaf is trimmed before the suffix is appended. No other member changed, and no forwarder was added to `tests/DAE.Server.Tests`' `TestEnvironment` - nothing there needs it.

**`UI.Tests.csproj` was not edited.** `System.Text.Json` and `System.Reflection.Metadata` are both in the shared framework, so the fixture adds no package and no reference; the project file was read to confirm it.

**Docs.** New sub-page `docs/architecture/third-party-code/resource-guard.md` (1,363 words of 1,500) in the shape `docs/architecture/devices/postgresql-device.md` uses; the parent `third-party-code.md` gains a short bold lead-in linking it and the `debt-third-party-resource-guard` clause now points at the fixture (parent re-measured at 1,488 of 1,500 - **13 words of headroom, so the next edit to that page almost certainly has to split it**); `docs/README.md` has the indented entry. Two `AGENTS.md` passages rewritten: the `tests/UI.Tests` description names the fixture and what it sweeps, and the K48 `<Reference>` rule now says a test run measures it, with what to do when it fails. No migration note and no notices change: `TestFixtureEnvironment` is in a test-only assembly that never ships and no package was added.

## The sweep's own figures, from this run

Measured on both configurations, identical in each (Debug and Release built and the fixture run in both):

| | This run | The ticket's hand measurement |
|---|---|---|
| Third-party managed assemblies swept | **192** | 192 |
| Native files skipped | **15** | 8 |
| This repository's own files skipped | **41** | 41 |
| Resource sets read | **176** | 176 |
| Raw (non-set) manifest resources skipped | **71** | 71 |
| Entries read | **101,324** (all 101,324 values non-null) | 101,324 |
| **Failures** | **0** | 0 |
| Time | 317-388 ms over four runs | 400-500 ms |

**The failure table is empty**, as planned, and every other figure reproduces exactly.

**The one deviation, and why.** Native files skipped is 15 rather than 8: the extra 7 are the application hosts beside our own programs (`Dataphoria.exe` and its six siblings), which are native executables carrying no managed resource. The ticket's TODO asked for a walk over `*.dll` **and** `*.exe`, and that is what landed; every other figure matching to the entry says the hand measurement swept `*.dll` only, so its "8" counted only the SQL Server network interface and the SQLite interop copies. Nothing is swept that was not swept before - the seven are skipped either way - and including `.exe` is what would cover a managed third-party program if one ever ships. A comment at the site says so.

## The two cases, and what each verifies

- **`EveryThirdPartyResourceSetReadsEveryEntry`** - the guard itself. Three claims: no shipped assembly fails to load at all; no resource set the manifest names comes back null; and the failure table agrees with the sweep **in both directions** - a failure that is not a row fails the run, and a row whose entry now reads fails the run too, so the table drains as components are replaced instead of going stale.
- **`TheSweepReachesTheAssembliesItMustReach`** - the guard on the guard, against the one way the case above could pass while checking nothing (a classification change that puts everything in the "ours" bucket, which no failure would report). Four anchors must be among the subjects and must each yield at least one resource set with at least one entry: `WeifenLuo.WinFormsUI.Docking.dll`, `...ThemeVS2005.dll` and `ICSharpCode.TextEditorEx.dll` out of `bin/`, and `System.Data.Odbc.dll` out of a library folder - whose path is asserted to be under the layout's `Libraries`, so the manifest half of the classification is anchored too. Entry counts are deliberately **not** pinned (these are package string tables that every bump moves); the reasoning is in the fixture's remarks.

No other test was added. The edge cases the ticket listed are settled by the design rather than by a case each, and the ticket said so.

## Validation

- `dotnet build Dataphor.slnx` and `dotnet build Dataphor.slnx -c Release`: 0 errors, no new warning.
- `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~ResourceTest|FullyQualifiedName~DataphoriaSyntaxModeTest"` - **24 passed, 1 s**. That is the new fixture's 2 cases, the five existing resource fixtures' 20, and `DataphoriaSyntaxModeTest`'s 2, which is in the set because `TestFixtureEnvironment` was edited and that is the other `tests/UI.Tests` fixture reading the layout through it. The same filter for `ThirdPartyResourceTest` alone was also run under `-c Release`.
- `python tools/docs-size-check/check_size.py` (26 architecture pages, 0 over), `tools/docs-link-check/check_links.py` (4,257 links, 0 errors), `tools/path-hygiene-check/check_paths.py` (0 findings), `tools/docs-migration-notes/check_notes.py` (323 entries, 0 errors).

**Both directions of the failure table were verified by making them fail**, rather than by inspection, with two temporary edits that were then reverted (the file's checksum and byte-order mark were re-checked afterwards, and `git status` shows only the intended files):

- A bogus row injected into `_recordedFailures` → the run fails on the stale-row assertion, naming the row and its ticket text.
- `ResourceManager` given a base name that cannot resolve → every set fails, the `(the set)` sentinel row shape is produced, and the run fails on the unrecorded-failure assertion with the exception type and message per row.

## What a reviewer should look at

- **The classification is the load-bearing part.** Read `IsOurs`, `ProjectAssetFileNames` and `OurLibraryFiles` against `tests/DAE.Server.Tests/HostProgramTest.cs`, which walks the same dependency files, and against `tools/notices-check/README.md`, which owns the manifest format. The unsafe direction is a third-party assembly taken for ours; the safe one is ours swept needlessly, and nothing asserts against the safe one on purpose.
- **Not exercised by today's layout, so verified only by reading**: the unloadable-assembly report, the null-resource-set report, and the missing-or-unreadable manifest failure. Each has a message naming the file and the build command; none has a case of its own, and a fixture-level test for them would need a deliberately broken layout.
- **`.exe` in the walk** (see the deviation above) - worth a second opinion on whether the figures should have been matched instead by sweeping `*.dll` only. The implementation followed the TODO.
- **One tripwire parked in the code**, a `NOTE:` above `ShippedAssemblyContext`: a loaded assembly's file stays mapped until the test process exits, so a run now holds 192 of the layout's files open where `EngineResourceTest` held nine. A build running at the same time as a test run could then fail to mirror the layout; nothing in CI or the ticket runner does both at once, and the fix if it ever bites is to read each subject out of a copy.
- **The parent architecture page has 13 words of headroom** (1,488 of 1,500). That is deliberate - the new text went on the sub-page - but it means the next ticket that touches `third-party-code.md` will have to split it rather than add a sentence.
- **Regression ring for this change**: the five existing `tests/UI.Tests` resource fixtures (the only other readers of embedded resources) and `DataphoriaSyntaxModeTest`. Nothing in `src/` was touched, so nothing an application can see changed.
