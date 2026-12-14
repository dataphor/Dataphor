description: A library should install on a server that holds only the other libraries it says it needs, and nothing checked that. Two libraries in the test-framework set turn out to break the rule, so this adds the check and fixes both.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/LibraryRegistrationCorpusTest.cs, tests/DAE.Server.Tests/SamplesCorpusTest.cs, tests/DAE.Server.Tests/CorpusLibrary.cs, tests/DAE.Server.Tests/TestServerInstance.cs, tests/libraries/TestFramework/Documents/Register.d4, tests/libraries/TestFramework/Documents/DataTypes.d4, tests/libraries/TestFramework.StressTest/Documents/Register.d4, tests/libraries/TestFramework.StressTest/Documents/Tables.d4, docs/migration-notes/catalog-and-libraries.md, docs/migration-notes.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
## What this is about

A library folder carries a descriptor (`<Name>.d4l`) naming the other libraries it requires, and a registration script (`Documents/Register.d4`) that the server runs when the library is registered. Nothing held the second to the first. Where they disagree, whether the library registers depends on what else the server happened to register first - so the same deployment works or fails depending on the order it installs things in.

The plan stage measured the class instead of estimating it, and the answer is different from the filing ticket's. **Two live instances were found in `tests/libraries/`, and the cost is lower than feared, and most of the work is already written.** What follows is the evidence, then the work.

## What the plan stage established

**`samples/` is already swept, and the sweep already caught this class once.** `tests/DAE.Server.Tests/SamplesCorpusTest.cs` gives each of the twelve sample libraries a server of its own carrying only that sample's requisite closure, registers it there, and derives its forms. That is exactly the pass this ticket was filed to ask for, one directory over. It is not theoretical: when `System.Internet`'s descriptor was dishonest, `SamplesCorpusTest.Register` carried a workaround to get past it - a hoist that registered `Frontend` ahead of the sample - and `bug-system-internet-registration-needs-frontend` deleted that hoist when it fixed the library (commit `264882f7`). `Sample.SendEmail` requires `System.Internet` first and `Frontend` second, so its case *is* the reproduction of that bug.

**Every library under `libraries/` registers against its declared closure alone.** Verified 2026-12-13 by starting an engine per library over a copy of `artifacts/layout/debug/Libraries` holding only that library's transitive requisite closure (`dataphor d4 run --in-process --library-directory … --script "EnsureLibraryRegistered('X');"`): all thirteen succeeded - `Connection`, `Frontend`, `General`, `MSSQLDevice`, `ODBCConnection`, `PGSQLConnection`, `PGSQLDevice`, `SQLDevice`, `Security`, `SimpleDevice`, `System.Integration`, `System.Internet`, `System.Platform`. **So the shipped set needs no exclusion list at all**, which was the filing ticket's second objection.

**Two of the ten libraries under `tests/libraries/` are dishonest, and one more cannot register on a bare server by design.** Same probe, same date:

| Library | What happened |
|---|---|
| `TestFramework` | **Defect.** Its descriptor declares only `System`; its `Documents/Register.d4` is one statement, `Frontend.ExecuteScript('TestFramework', 'DataTypes');`. Fails with *Unable to resolve operator reference "Frontend.ExecuteScript"*. This is the same defect `System.Internet` had. |
| `TestFramework.StressTest` | **Defect.** Declares only `TestFramework`; its `Register.d4` is `Frontend.ExecuteScript('TestFramework.StressTest', 'Tables');`. Same failure, and it was hidden behind `TestFramework`'s until that one was patched. |
| `TestFramework.Coverage.Devices` | **Not a defect.** Its registration script alters a device named `TestingDevice`, which `Documents/DeviceMSSQL.d4` says in as many words is created by whoever registers the library, not by the library. Fails with *Runtime error: Unknown identifier "TestingDevice"*. `TestFramework.Coverage` requires it and so fails through it. |

`TestFramework.Coverage.Base` passes only by luck of the order: its descriptor happens to list `Frontend` before `TestFramework`, so `Frontend` is registered first. That is precisely the fault this ticket is about, caught in the act.

The other six - `LibraryLoadingProbe`, `TestFramework.Controls`, `TestFramework.Coverage.Scripts`, `TestFramework.Perf`, `TestFramework.SQLRecorder`, and `TestFramework` itself once patched - register cleanly.

**The fix for both defects was verified before being written down.** Moving each library's one document into its own `Register.d4` and deleting the document - the treatment `bug-system-internet-registration-needs-frontend` gave `System.Internet` - makes both register against their declared closure. Checked by patching an out-of-tree copy of the layout and re-running the probe: `TestFramework` OK, `TestFramework.StressTest` OK. The documents are small (`DataTypes.d4` is 25 lines holding three `create type` statements; `Tables.d4` is 15 lines holding one `create table`), and `Documents/Register.d4` is each library's only reference to its document - greped across the tree.

**The cost is about four seconds per library.** `SamplesCorpusTest`'s nine server-starting cases measured 4.0 s to 5.1 s each (`dotnet test … --filter FullyQualifiedName~SamplesCorpusTest --logger trx`, Debug, 2026-12-13, 38 s for the fixture), and that includes copying the closure, starting the engine, registering, and deriving every page type of every surface. `Sample.Rental` derives nothing and still took 4.1 s, so nearly all of it is the fixed cost of a fresh engine on a fresh catalog. Twenty-three cases over the two remaining roots is therefore **about 1 m 40 s**, on the same machine class. Measure it and record the real figure, as the samples pass's documentation does.

## What to build

A new fixture, `tests/DAE.Server.Tests/LibraryRegistrationCorpusTest.cs`, modelled closely on `SamplesCorpusTest` - same discovery, same per-case server, same "a recorded list is asserted against the tree in both directions" idiom. It covers the two roots the samples pass does not: `libraries/` and `tests/libraries/`.

One case per library folder, named after the library. Each case resolves the library's requisite closure in the runtime layout, starts a `TestServerInstance` carrying exactly those folders, and asserts `EnsureLibraryRegistered('<name>')` succeeds. No derivation: that is L5's and the samples pass's job, and most of these libraries define no surface.

The pieces exist. `CorpusLibrary.DiscoverLibraries` is the discovery rule, `CorpusLibrary.RequisiteClosure` the closure walk, and `TestServerInstance(string, IEnumerable<string>)` takes a list of folders. None of them needs changing; the fixture is the sixth caller of the same three.

**One recorded list**, in the shape `SamplesCorpusTest.NeedsADatabaseServer` uses - one entry carrying both the reason and an ordinal substring of the error the attempt still fails with, so an entry cannot be written without the text that justifies it:

- `TestFramework.Coverage.Devices` - *its registration script alters the device `TestingDevice`, which the library's own `DeviceMSSQL.d4` records is created by whoever registers the library rather than by the library itself* - `Unknown identifier "TestingDevice"`.
- `TestFramework.Coverage` - *requires `TestFramework.Coverage.Devices`, so registering it fails on that library's device* - same text.

These two are **attempted and held to the recorded text**, not skipped. They fail fast against nothing (no driver, no connect timeout: 6.6 s and 6.9 s in the probe, which is one server start), so there is nothing to buy by skipping them, and an attempt that failed differently is a regression worth a red run. This is unlike the samples pass's three database-server entries, which skip unattempted because each waits out a driver timeout; say so in the remarks, so the difference between the two fixtures' lists reads as deliberate.

A second list, empty, for a library the build does not assemble into the runtime layout - `SamplesCorpusTest.NotInTheRuntimeLayout`'s counterpart. Every library in both roots is in the layout today (verified), so it starts empty and is kept for the next library that arrives with an unconverted project, asserted against the tree in both directions the way its sibling is.

## Edge cases & interactions

- **`General` resolves to an empty closure.** `CorpusLibrary.LibrariesWithNoFolder` holds `System` and `General`, so `RequisiteClosure("General")` returns **no entries at all** - not even `General` itself. Its case therefore starts a server carrying no library folders and registers a library the server creates for itself. Verified to work (3.9 s), but the fixture must not assume the closure is non-empty or that its last entry is the library under test. *Verified by: the `General` case itself, which is the boundary.*
- **A folder name must be unique across both roots**, because the folders a server carries come from the layout, which is one flat directory. The 35 descriptors in the tree are disjoint across the three roots today. A collision would make two cases carry the same folder silently. *Verified by: an assertion that the discovered names across the two roots are distinct - one case, with the other list-agreement assertions.*
- **A library's assembly is loaded once per process, from the first copy that loaded it** (the note on `TestServerInstance`). So a case running after another that registered the same library proves the catalog and operator dependency, not that this copy's files are complete. Say that in the fixture's remarks and point at `LibraryLoadingTest`, whose `LibraryLoadingProbe` arms own the file-location claim and prove it properly. *Verified by: inspection; it is a limitation to state, not to test.*
- **No parallelism.** Two engines in one process share engine static state; each case starts a server, so the fixture is not `[Parallelizable]`, with the same one-line reason `SamplesCorpusTest` carries. *Verified by: the attribute's absence and the comment, as in the sibling fixture.*
- **A requisite the descriptor declares but registration does not need** is the opposite error and is **out of scope**: catching it means registering the closure minus one library at a time, which multiplies the server starts. Record it as a `NOTE:` at the fixture, in the accepted-tradeoff form, so the next reviewer does not re-derive it.
- **One case per library, rather than only the libraries nothing else requires.** A library in another covered library's closure is already registered under the same isolation conditions, so the minimal covering set is 8 of the 13 under `libraries/` and would save about 20 s. It is not worth it: a failure would then be reported against a library that merely requires the broken one, and a library added to a root would not get a case of its own. Record this as a `NOTE:` too - it is the obvious reduction and a reviewer will think of it.
- **`Upgrades/Upgrade.<version>.d4` scripts are not run**, for the reason `SamplesCorpusTest.Register`'s `NOTE:` already gives; `library-upgrade-scripts` and `debt-library-upgrades-coverage` own that.
- **`tests/libraries/TestFramework.Coverage.Scripts` holds documents that do not parse** (nine of them are in `ParserRoundTripCorpusTest.AllowList`). Registration runs only `Register.d4`, so its case passes; verified.
- **Deleting two documents touches two corpus passes.** `ParserRoundTripCorpusTest` parses every `.d4` in the repository, so it simply loses two cases - neither file is in its `AllowList` or `FormatTemplates` (checked), so no suppression entry goes stale. Re-check both lists after the deletion rather than assuming.
- **Run-time cost in CI.** CI runs the suite in Debug and Release on every push, so this adds about 1 m 40 s twice per push. That is the honest price of the guard and it belongs in the fixture's own documentation, as the samples pass's does.

## Why the two libraries are fixed this way

Inlining the document, rather than declaring `Frontend` in the two descriptors. Three reasons, all checkable: it is what `bug-system-internet-registration-needs-frontend` did to the same defect, so the tree has one treatment for it rather than two; it keeps the user-interface layer out of the engine test framework's requisite closure, where declaring `Frontend` on `TestFramework` would propagate it to every library that requires `TestFramework`, `TestFramework.StressTest` included; and it changes no downstream closure at all. Both halves were verified to register before this was written down.

What it costs: each library loses a document, which is a change an application could notice, and so owes a migration note. That is the same bargain the `System.Internet` fix struck and the note it added is the template.

## The migration note needs room that the page has not got

`docs/migration-notes/catalog-and-libraries.md` measured **3,923 words of its 4,000-word cap** on 2026-12-13, and the `System.Internet` entry this one is modelled on is about 95 words. So the entry will not fit, and the documented answer is to split the page rather than to cut the entry down - `tools/docs-migration-notes/README.md` records four such splits in the last week and the method: move one subject's entries to a child page, rewrite the links inside them for the child's folder, link the child from the parent and from both indexes, and move their `pages.tsv` lines with them, re-keying any entry whose text the link rewrite changed.

**Recommended subject: the catalog store.** Four of the page's seventeen entries are about the store rather than about libraries - the SQLite store replacing SQL Server Compact, the SQL Server store, the PostgreSQL store, and when a transaction holds the store's write lock. They measure 751 words together, which leaves the parent near 3,170 and a child near 800. The boundary is the page's own title read as two subjects. Confirm the counts before moving - re-measure, never quote these figures.

Do the split only if the entry really does not fit after it is written. One entry covering both libraries is the right shape (they are the same change to two libraries), not two.

## What is deliberately not in scope

- **`samples/`**: already covered by `SamplesCorpusTest`, which is where it belongs, since those cases also derive. The new fixture's remarks should say so, so that a reader does not read the two roots as a forgotten third.
- **A static check over the registration scripts** instead of a sweep. All three instances found so far are *library-qualified* calls (`Frontend.ExecuteScript`), which a text-level check could catch for nothing. It is not enough: `Security` and `TestFramework.Coverage.Devices` write the same call *unqualified*, so the next instance may carry no library name at all, and a registration script can need a document, a device or a tag as readily as an operator. A static check would also be a second, approximate model of D4 name resolution - the thing `CorpusLibrary.ReadRequisites` deliberately avoids by reading descriptors with the engine's own deserializer.
- **`dataphor library validate`** cannot do this and says so itself: *"PARSING IS NOT COMPILING: a library this verb passes can still fail to register, because what a registration script does needs a catalog to do it against."*
- **No architecture text.** The guard is a test, not an architectural change, and `docs/architecture/libraries-and-class-loading.md` is at 1,469 words of its 1,500-word cap, so adding text there would force a second split for no gain.

## TODO

- Move the three `create type` statements of `tests/libraries/TestFramework/Documents/DataTypes.d4` into `Documents/Register.d4` in place of its `Frontend.ExecuteScript` call, byte-exact apart from the line-ending conversion the destination file's convention requires, and delete the document. Preserve the destination's byte-order-mark state, line endings and tabs.
- Do the same for `tests/libraries/TestFramework.StressTest/Documents/Tables.d4` into its `Register.d4`, keeping the file's own `//*` section marker.
- Re-check `ParserRoundTripCorpusTest.AllowList` and `FormatTemplates` for both deleted paths, and `coverage-manifest.json` for either document name.
- Write `tests/DAE.Server.Tests/LibraryRegistrationCorpusTest.cs`: discovery over `libraries/` and `tests/libraries/` through `TestEnvironment.RepositoryDirectory`, closure resolved in `TestEnvironment.LibrariesDirectory`, one case per library, one `TestServerInstance` per case, `EnsureLibraryRegistered` asserted.
- Add the two recorded lists with their assertions in both directions: the libraries that cannot register on a bare server (two entries, each carrying its reason and the ordinal substring of the error its attempt must still fail with) and the libraries the build does not assemble into the layout (empty).
- Add the corpus-is-not-empty case for both roots, and the case asserting the discovered names are distinct across them.
- Add the two `NOTE:` comments named under *Edge cases & interactions*: the declined closure-minus-one check, and the declined reduction to the libraries nothing else requires.
- Run the fixture, record its measured wall clock, and state it in the fixture's own documentation.
- Add one migration-note entry covering both library changes, with a `Look for` cell naming what an application would contain. Split `docs/migration-notes/catalog-and-libraries.md` first if the entry does not fit; follow the method in `tools/docs-migration-notes/README.md` and move the `pages.tsv` lines with the entries. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Record the new pass in the two places the samples pass is recorded: the **L7 Applications** row of the WS3 layer table in `docs/modernization-plan.md`, and a paragraph in `AGENTS.md` beside the *Sample application corpus* one, naming what it covers, what it excludes and what it costs.
- Correct the stale sentence in `SamplesCorpusTest`'s `SqlDeviceLibraries` remark while in the file: it says the build does not assemble `PGSQLDevice` yet, and the layout has held its folder since `device-pgsql-port`.
- Build, then run the targeted set: the new fixture, `SamplesCorpusTest`, `LibraryLoadingTest`, `ParserRoundTripCorpusTest`, and enough of `CoverageScripts` to exercise the changed libraries. The coverage runner registers `TestFramework.Coverage.Base` in its template instance, and that library's closure includes `TestFramework`, so any coverage script run at all proves the three types still get created - and the `Timings` script is the one that registers `TestFramework.Perf`. Nothing registers `TestFramework.StressTest`, so the new fixture is its only cover. Name the filters used in the handoff.
