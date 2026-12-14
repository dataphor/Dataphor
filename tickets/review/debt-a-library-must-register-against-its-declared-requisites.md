description: A library should install on a server that holds only the other libraries it says it needs, and nothing checked that. A new test now checks every library in the repository, and the two that broke the rule are fixed.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/DAE.Server.Tests/LibraryRegistrationCorpusTest.cs, tests/DAE.Server.Tests/SamplesCorpusTest.cs, tests/libraries/TestFramework/Documents/Register.d4, tests/libraries/TestFramework.StressTest/Documents/Register.d4, docs/migration-notes/catalog-and-libraries.md, docs/migration-notes/catalog-and-libraries/the-catalog-store.md, docs/migration-notes.md, docs/README.md, docs/migrating-to-4.0.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
## What landed

**A new fixture, `tests/DAE.Server.Tests/LibraryRegistrationCorpusTest.cs`.** One case per library folder under `libraries/` and `tests/libraries/` - 23 today, found by walking the two folders. Each case resolves that library's requisite closure in the runtime layout, starts a `TestServerInstance` carrying exactly those folders and nothing else, and asserts `EnsureLibraryRegistered('<name>')` succeeds. No derivation. Three further cases hold the corpus itself: each root holds libraries, no library name appears in two roots, and the two recorded lists agree with the tree in both directions. Modelled closely on `SamplesCorpusTest`, which covers the third root (`samples/`) and is not duplicated here. Nothing in `CorpusLibrary`, `TestServerInstance` or `TestEnvironment` needed changing - the fixture is the second one built on the same discovery rule and closure walk.

**Two libraries fixed.** `TestFramework` and `TestFramework.StressTest` each had a one-statement `Documents/Register.d4` that called `Frontend.ExecuteScript` - an operator the `Frontend` library defines and neither descriptor declares - to run a document of their own. Each document's statements are now in that library's own `Register.d4` and the document file is deleted: `tests/libraries/TestFramework/Documents/DataTypes.d4` (three `create type` statements) and `tests/libraries/TestFramework.StressTest/Documents/Tables.d4` (one `create table`, with its `//*` section marker). The moved text is byte-exact; both destination files keep their tabs, CRLF endings and byte-order-mark state (neither has a BOM). This is the treatment `bug-system-internet-registration-needs-frontend` gave the same defect in a shipped library, so the tree has one treatment for it rather than two, and it keeps the user-interface layer out of the engine test framework's requisite closure - which declaring `Frontend` on `TestFramework` would not have done, since every library that requires `TestFramework` would have inherited it.

**Two recorded lists in the fixture**, both asserted against the tree in both directions:

- `CannotRegisterOnABareServer` - two entries, each carrying its reason and an ordinal substring of the error its attempt must still fail with. `TestFramework.Coverage.Devices` (its registration script reaches a device named `TestingDevice`, which the library's own `DeviceMSSQL.d4` records is created by whoever registers the library) and `TestFramework.Coverage` (requires it, so it fails through it). Both fail with `Unknown identifier "TestingDevice"`. They are **attempted** and held to that text, not skipped, and reported as warnings - which VSTest shows as Skipped.
- `NotInTheRuntimeLayout` - empty. Every library in both roots is in the layout today; the list is kept because a library arriving with an unconverted C# project needs somewhere to go other than a failing case.

**Two accepted-tradeoff `NOTE:` comments at the fixture**, as the plan asked: the declined closure-minus-one check (an over-declared requisite is the opposite error and is out of scope), and the declined reduction to the 8 libraries of `libraries/` that nothing else requires. The 8-of-13 figure was re-derived from the descriptors rather than quoted.

**Documentation.** One migration-note entry covering both library changes, with its `pages.tsv` line. The L7 row of the WS3 layer table in `docs/modernization-plan.md` names the new pass. `AGENTS.md` has a paragraph beside the *Sample application corpus* one, and its skip list now names the two held-to-a-recorded-failure cases. The stale sentence in `SamplesCorpusTest.SqlDeviceLibraries`'s remark - which said the build does not assemble `PGSQLDevice` yet - is corrected.

## The migration-notes page was split first

`docs/migration-notes/catalog-and-libraries.md` stood at 3,923 of its 4,000-word cap, and the entry put it at 4,047 - 47 over, measured before the split by appending the entry to a scratch copy. Split by the method in `tools/docs-migration-notes/README.md`: the four entries about where the catalog itself is kept (the embedded SQLite store, the SQL Server store, the PostgreSQL store, and when a transaction holds the store's write lock) moved to `docs/migration-notes/catalog-and-libraries/the-catalog-store.md`. Parent 3,304 words afterwards, child 845. The split was done by script, not by hand.

Details a reviewer should check rather than take on trust:

- **Two of the four moved rows held a link, each in its `What to do` cell**, and both were repointed for the child's extra folder of depth (`devices-and-connections.md` → `../devices-and-connections.md`; `../users-guide/dataphor-service.md#the-settings` → `../../...`). **No row was re-keyed**, because `pages.tsv`'s key hashes the `Change` cell alone and none of the four `Change` cells holds a link - the script asserted that rather than assuming it.
- **The page's only `nothing literal` cell moved to the child.** `docs/migrating-to-4.0.md` lists the pages holding such cells page by page, so that list now names the child instead of the parent; the counts there (30 hits on 16 pages, 25 whole-cell) are unchanged.
- **The parent's scope sentence lost "The catalog store"** and gained a pointer to the child; both indexes (`docs/migration-notes.md`, `docs/README.md`) list the child under its parent and the parent's one-line scope dropped the store.
- **The split boundary is a judgment call.** The page's title reads as two subjects and the store entries are the smaller one; a reviewer who thinks the cut belongs elsewhere should say so now rather than after the next append.
- `tools/docs-migration-notes/README.md` records this split in the paragraph that records the previous four, and its "pages cut on an ordinary append" count went from five to six.

## Use cases, and how each was checked

| What it should do | How to see it |
|---|---|
| A library with a dishonest descriptor fails | Put `Frontend.ExecuteScript('TestFramework', 'DataTypes');` back in `tests/libraries/TestFramework/Documents/Register.d4` (with the document) and run the `TestFramework` case: it fails with *Unable to resolve operator reference "Frontend.ExecuteScript"*. That is the reproduction. |
| The two fixed libraries register against their declared closure | The `TestFramework` and `TestFramework.StressTest` cases pass. `TestFramework`'s server carries no folder at all besides its own (it requires only `System`); `TestFramework.StressTest`'s carries `TestFramework` and nothing else. |
| A library with an empty closure still works | The `General` case: `CorpusLibrary.LibrariesWithNoFolder` holds `General`, so its closure is **no entries at all** and its server carries no library folder. The fixture must not assume the library under test is the closure's last entry, or that there is one; this case is that boundary. |
| A recorded failure that starts passing fails the run | Delete either `CannotRegisterOnABareServer` entry and the case fails with "now registers … so its entry has to go". Change the recorded text and it fails naming both texts. |
| A list entry naming a library that is gone fails the run | `EveryLibraryIsAccountedFor`. |
| A root that moves does not silently cover nothing | `EveryCorpusRootHoldsLibraries` - one assertion per root inside `Assert.Multiple`. |
| Two libraries of one name in two roots are caught | `NoLibraryNameAppearsInTwoRoots`. The folders a server carries come from the layout, which is one flat directory, so a collision would make two cases carry the same folder silently. |
| The three moved `create type`s still exist for the libraries that need them | Any coverage script at all: the coverage runner's template registers `TestFramework.Coverage.Base`, whose closure includes `TestFramework`. Checked with the `Tables` and `Timings` scripts. |
| `TestFramework.Perf` still registers | The `Timings` coverage script, which registers it. |
| Nothing else covers `TestFramework.StressTest` | Nothing registers it anywhere else in the suite, so the new fixture's case is its only cover - which is also why its defect had gone unnoticed. |

## Tests

| Test | What it verifies |
|---|---|
| `LibraryRegistrationCorpusTest` - 23 per-library cases | Each library in `libraries/` and `tests/libraries/` registers on a server carrying only its declared requisite closure. The `TestFramework` and `TestFramework.StressTest` cases are the reproductions of the two defects fixed here. |
| `LibraryRegistrationCorpusTest.EveryLibraryIsAccountedFor` | The two recorded lists and the tree agree in both directions, and no library is in both lists. |
| `LibraryRegistrationCorpusTest.EveryCorpusRootHoldsLibraries` | Neither corpus root has silently stopped covering anything. |
| `LibraryRegistrationCorpusTest.NoLibraryNameAppearsInTwoRoots` | A folder name is unique across the roots, which is what makes "the folder a server carries" unambiguous. |

No other test was added. `ParserRoundTripCorpusTest` simply loses two cases with the two deleted documents; neither path was in its `AllowList` or `FormatTemplates` (re-checked, and that fixture asserts every listed path exists, so a stale entry would have failed the run). `coverage-manifest.json`'s `Tables` entry is the `TestFramework.Coverage.Scripts` script of that name, not the deleted `TestFramework.StressTest` document - confirmed by running it.

## What was run

`dotnet build Dataphor.slnx` - succeeded, 0 errors.

Targeted set, Debug, 2026-12-13:

- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LibraryRegistrationCorpusTest"` - 26 cases, 24 passed, 2 skipped (the two recorded warnings), **1 m 27 s**, exit 0. This is the measurement recorded in the fixture's own remarks and in `AGENTS.md`.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LibraryRegistrationCorpusTest|FullyQualifiedName~SamplesCorpusTest|FullyQualifiedName~LibraryLoadingTest|FullyQualifiedName~ParserRoundTripCorpusTest"` - 739 passed, 21 skipped, 760 total, 2 m 14 s. The 21 skips are the expected ones: the parked legacy documents of `ParserRoundTripCorpusTest`, the three SQL Server samples, and the two recorded library-registration warnings. No `TearDown failed for test fixture StatementChangeCheckSetUp` line.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~CoverageScripts.Timings|FullyQualifiedName~CoverageScripts.Script.Timings|FullyQualifiedName~CoverageScripts.Tables|FullyQualifiedName~CoverageScripts.Script.Tables"` - 2 passed, 15.8 s, exit 0; the template registered `Frontend` and `TestFramework.Coverage.Base` as usual.

Documentation checks, all clean: `python tools/docs-migration-notes/check_notes.py` (350 entries on 35 pages, 0 errors), `python tools/docs-size-check/check_size.py` (64 files, 0 over the limit), `python tools/docs-link-check/check_links.py` (4,308 links, 0 errors), `python tools/path-hygiene-check/check_paths.py` (0 findings), `python -m unittest discover -s tools/docs-migration-notes` (9 tests, OK).

No pre-existing failure was met.

## Known gaps and judgment calls

- **CI wall clock grows by about three minutes per push** (1 m 27 s in Debug and again in Release). Locally the fixture's class name starts with `L`, so it lands in the `[ABD-N]` part of the six part commands, taking that part from about 3 minutes to about 4.5 - below the ~6-minute threshold `AGENTS.md` sets for splitting a part, so no part was cut. Said in both `AGENTS.md` and the fixture's remarks. If the reviewer thinks the price is wrong, the two `NOTE:` comments name the two reductions already weighed and declined.
- **Both recorded entries were only verified with no SQL Server configured.** `DATAPHOR_TEST_MSSQL` is unset on this machine. The failure is *Unknown identifier "TestingDevice"* - a name that is simply not in the catalog, with no device started and no driver reached - and this fixture's server carries nothing that would create it, so a configured machine should see the identical error; but that is reasoning, not a measurement, and the entries are deliberately **not** conditioned on `TestEnvironment.MSSQLConfigured`. Worth confirming on a machine that has a server.
- **The fixture proves the catalog and operator dependency, not that a library folder's files are complete.** A library's assembly is loaded once per process from the first copy that loaded it, so a case running after another that registered the same library inherits that load. The remarks say so and point at `LibraryLoadingTest`, which owns the file-location claim properly. This is a limitation to state, not a defect.
- **Out of scope by decision, not by oversight**: a requisite the descriptor declares that registration does not need (the `NOTE:` at the fixture says what catching it would cost); a static text check over the registration scripts instead of a sweep (two of the three known instances write the call *unqualified*, so a text check would miss the next one, and it would be a second approximate model of D4 name resolution); `samples/`, which `SamplesCorpusTest` covers; `Upgrades/Upgrade.<version>.d4` scripts, which `library-upgrade-scripts` and `debt-library-upgrades-coverage` own. No architecture text was added - the guard is a test, and `docs/architecture/libraries-and-class-loading.md` is at 1,469 of its 1,500-word cap.
- **Worth a reviewer's eye**: the new entry's `Look for` cell names `TestFramework`, `TestFramework.StressTest`, `ExecuteScript`, `DataTypes` - it deliberately does not name `Tables`, which is too common a word to be a useful search term and which `ExecuteScript` plus the library name already finds.

## Review's own test ring

Widen to the fixtures a regression from these changes would show up in, which the implement stage did not run: the other library fixtures in `DAE.Server.Tests` (`LibraryAttachTest`, `LibraryDropTransactionTest`, `LibraryUpgradeRestartTest`, `CliLibraryCommandTest`), the Frontend fixtures that register `TestFramework`-family libraries (`FrontendFixture`'s dependants, `FormCustomizationTest`, `FrontendDerivationGoldenTest`), and more of `CoverageScripts` than the two scripts run here - the `TestFramework` types reach every script through the template's `TestFramework.Coverage.Base`. Nothing in this diff touches the lexer, parser, compiler or build infrastructure, so the part commands should not be needed.
