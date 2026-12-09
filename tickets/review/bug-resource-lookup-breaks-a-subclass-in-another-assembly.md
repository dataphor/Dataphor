description: A form, editor or database driver that a customer extends in their own code could fail to start, because several places in the product looked for their own built-in pictures and setup scripts in whichever assembly the object's class happened to come from rather than the one the files are really in. Fixed at all ten sites, with a source check that keeps the mistake out.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/TextEditor/D4Editor.cs, src/windows/Dataphoria/AboutForm.cs, src/windows/ConfigurationUtility/ApplicationForm.cs, src/windows/ConfigurationUtility/ConfigForm.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, src/engine/Server/Device.Catalog/ServerCatalogDevice.cs, src/engine/DAE/Device.Catalog/CatalogStore.cs, tests/UI.Tests/RunTimeClassAssemblyTest.cs, docs/migration-notes/extensions-user-interface.md, docs/migration-notes/devices-and-connections.md, docs/migration-notes/extensions-catalog.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# What landed

Ten sites read a file, or reported a version, through `GetType().Assembly` - the assembly of *this object's run-time class* - where the file or the version exists in one assembly only. Every one of them now names its own assembly through a class known to live in it, `typeof(SomeClassInThisAssembly).Assembly`, the spelling `DBFile.InitializeImages` and `BaseForm.EmbedErrors` already used. The eleventh occurrence, `CatalogStore.cs`, is deliberately left asking the run-time class and now carries a comment saying why.

| File | What changed |
|---|---|
| `libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLDevice.cs` | `RegisterSystemObjectMaps` (`SystemCatalog.d4`) and `EnsureOperators` (`SystemCatalog.sql`) |
| `libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs` | the same two, its own copies |
| `src/windows/Dataphoria/TextEditor/D4Editor.cs` | `InitializeStatusBar`'s `Rider.gif` |
| `src/windows/Dataphoria/Dataphoria.cs` | the private `LoadBitmap`, which the three live-designer toolbar bitmaps go through |
| `src/windows/Dataphoria/AboutForm.cs` | the version in the about box |
| `src/windows/ConfigurationUtility/ApplicationForm.cs` | the tray icon and the window's status bitmap |
| `src/windows/ConfigurationUtility/ConfigForm.cs` | the dialog's window icon |
| `src/engine/Server/Device.Catalog/ServerCatalogDevice.cs` | the `Version` column of `System.ServerSettings` |
| `src/engine/DAE/Device.Catalog/CatalogStore.cs` | **unchanged**; a comment added saying the run-time class is correct here, because each store embeds its own copy of the seed script, and pointing at `StoreContractTests.SeedCatalogSchema` |

Each changed site carries a short comment in the manner of the one at `DBFile.InitializeImages`: what file lives in this assembly only, and what a subclass in another assembly saw. The two configuration-utility comments and the `Dataphoria.LoadBitmap` one say in as many words that **nothing can reach the fault there** - `DAEConfigUtil` is an executable nothing references, and no subclass of the development environment exists - so a later reader does not take them for a fault someone hit. The two devices and `D4Editor` are the reachable ones and read in the past tense.

`src/client/Frontend.Client/ScriptAction.cs:385` was left alone: a script's referenced assemblies are collected from the nodes it was given, where the run-time class is the point.

## The guard

One new fixture, `tests/UI.Tests/RunTimeClassAssemblyTest.cs`, modelled on `RetiredDomainTest` almost line for line: it reads the checked-in C# under `src` and `libraries` through `TestRepository.CheckedInSources`, skips lines that start with `//`, matches `GetType\(\)\.Assembly(?![A-Za-z])` (so `GetType().AssemblyQualifiedName`, three times in `Compiling/Compiler.cs`, is not a match) and asserts twice: unrecorded occurrences are empty, **and** the recorded ones are exactly the two-entry list, so one of them disappearing is also a diff. The allowlist holds `CatalogStore.cs` and `ScriptAction.cs`, each with its one-line reason.

The failure message teaches the rule rather than reporting a count: it names the file and line (the reported collection is `path:line` strings) and says to use `typeof(SomeClassInThisAssembly).Assembly`, or to add the site to the list with its reason.

**The guard was checked for teeth, not just for green.** Replaying its exact logic against the sources at `HEAD` (via `git show`) finds **11 unrecorded occurrences and the 2 recorded ones** - the eleven being precisely the ten sites fixed plus `ApplicationForm`'s second line. Against the working tree it finds 0 and 2. So the pass fails on the old tree and passes on the new one, which is what a reproduction has to do.

No behavioural case was added. Most of these sites cannot be reached by a test at all (a live back end *and* a registered derived device; a notification icon and writes under `%ProgramData%`; a whole program), so a case per site would have covered the two cheapest and left the exposed ones bare.

## Migration notes

Three entries, one per group of classes whose subclass starts working, each with its `Look for` cell and a line in `tools/docs-migration-notes/pages.tsv`:

- `docs/migration-notes/extensions-user-interface.md` - `D4Editor`, `Dataphoria.LoadBitmap` and the about box's version, in one entry beside the `DBFile` and `BaseForm` entries this is the rest of.
- `docs/migration-notes/devices-and-connections.md` - both SQL devices in one entry (the same fault in two copies of the same code), the way the `DBFile` entry folds in the two design-time editors.
- `docs/migration-notes/extensions-catalog.md` - `ServerCatalogDevice`'s version column.

**No entry for the two configuration-utility forms**, as the implement ticket directed: `DAEConfigUtil` is an executable nothing references and no extension can derive from its dialogs, so there is nothing an application could notice.

`python tools/docs-migration-notes/check_notes.py` → 296 entries on 25 pages, 0 errors. `python tools/docs-size-check/check_size.py` → 49 files checked, 0 over the limit.

# What to test, validate and use

**The thing to check first** is that each comment's claim about reachability matches the code - that is the part a reviewer can falsify by reading, and the part I wrote from the implement ticket's analysis rather than re-deriving. In particular: `Engine.CreateCatalogDevice` is virtual and `Server` overrides it (the `ServerCatalogDevice` claim), and the catalog's `Designers` table route from `Dataphoria.OpenDesigner` through `Type.GetType` is what makes a derived `D4Editor` a supported thing (the `D4Editor` claim, documented by `DesignerRegistrationTest`).

**The guard's one blind spot, recorded as a `NOTE:` in the fixture's remarks:** it sees one spelling. The same wrong assembly reached another way - `Assembly.GetAssembly(GetType())`, `GetType().Module.Assembly`, a type handed to a helper that reads its `Assembly` - would go unseen. None of those appears in the tree today (checked: no match for `GetAssembly(` or `.Module.Assembly` under `src` or `libraries`). The remarks say to widen the regex rather than add a second fixture if one turns up.

**Live back ends are the only way to prove the device half** and both were used. The two devices' scripts are read during device *start*, so a passing live device fixture is the proof that `RegisterSystemObjectMaps` and `EnsureOperators` still find their scripts - had the stream come back null, the SQL Server device would have thrown during start and the PostgreSQL device would have come up with no type maps and no `DAE_` functions, failing every case.

## Tests run

Always built first: `dotnet build Dataphor.slnx` → 0 errors.

| Command | Result |
|---|---|
| `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~RunTimeClassAssemblyTest\|FullyQualifiedName~HardCodedResourceNameTest\|FullyQualifiedName~DataphoriaResourceTest\|FullyQualifiedName~ConfigurationUtilityStartupTest\|FullyQualifiedName~DataphoriaFormConstructionTest\|FullyQualifiedName~RetiredDomainTest\|FullyQualifiedName~DesignerRegistrationTest\|FullyQualifiedName~ControlResourceTest\|FullyQualifiedName~WindowsClientResourceTest"` | 47 passed, 0 failed, 3 s |
| `DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=True;Encrypt=False' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest"` | 2 passed, 1 skipped (`TheDeviceCoverageCorpusRunsAgainstTheServer`, the recorded known-failure `test-pre-3-1-scripts-policy`), 15 s |
| `DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest"` | 7 passed, 1 skipped (the same corpus case), 33 s. Server reported *PostgreSQL 16.2* |

Three filters beyond the implement ticket's list, because the diff touches what they read: `DesignerRegistrationTest` (the derived-designer contract the `D4Editor` claim rests on), `ControlResourceTest` and `WindowsClientResourceTest` (the embedded-resource records whose asking side `HardCodedResourceNameTest` checks).

**How the back ends were reached, since neither is a service here.** SQL Server: `sqllocaldb start MSSQLLocalDB` (SQL Server 2016, no elevation needed). PostgreSQL: Docker does not answer on this machine, so a throwaway trust-auth cluster from the installed PostgreSQL 16 binaries - `initdb -D <scratchpad>/pgdata -U postgres --auth=trust`, then `pg_ctl ... -o "-p 15432 -c listen_addresses=127.0.0.1" start` - stopped again afterwards. The cluster is in the session scratchpad; nothing was left running.

**No pre-existing failures surfaced.** The two skipped cases are recorded known-failures of the device coverage corpus, not failures of this run. `tickets/.pre-existing-error.md` was not written.

## Not run, and why

No regression ring and no part commands - those are review's, by the project's stage rule. The ring a reviewer should widen to: the rest of `tests/UI.Tests`, and for the engine side the `Catalog.*` coverage scripts (the `ServerCatalogDevice` and `CatalogStore` arms of the diff) together with `StoreContractTests`, which is the fixture the `CatalogStore` comment cites. The device translation goldens (`MSSQLDeviceTranslationGoldenTests`, `PGSQLDeviceTranslationGoldenTests`) are cheap and cover the two device files from the other side.

## One measurement worth carrying

`docs/migration-notes/devices-and-connections.md` is now **3,841 words of its 4,000-word cap** (`python tools/docs-size-check/check_size.py --limit 2500` prints the per-page counts). The next device entry of any length will trip the gate, whose answer is to split the page into a child under `docs/migration-notes/devices-and-connections/` rather than raise the cap. Not parked as a code `NOTE:`: the size check is itself the tripwire and fails the moment it matters. `extensions-user-interface.md` is at 3,615 and `extensions-catalog.md` at 2,635.

## Source hygiene

Every edit went through a Python script doing exact-string replacement on bytes, so each file kept its byte-order-mark state, its CRLF endings and its own indentation (the two device files space-indented, the `src/windows` and `src/engine` files tab-indented). Verified after the fact: no file gained or lost a BOM and no file has a bare LF. The new fixture is UTF-8 with BOM, CRLF, tab-indented, matching `RetiredDomainTest`.
