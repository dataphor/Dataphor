# Test coverage report

What the test suite reaches in the engine, and what it does not, measured on one full run of the suite with Microsoft's coverage collector switched on. Everything from *Line coverage per assembly* down is the output of `tools/coverage-report/coverage_report.py`, and the next run replaces it wholesale; this head is written by hand and says where the numbers came from and how to read them.

## This run

| | |
|---|---|
| Date | 2026-12-25 |
| Commit | `2d6100c9` |
| Configuration | Debug, .NET 10, Windows x64 |
| Machine | a development machine with 8 logical processors, running up to four parts at once |
| Databases | SQL Server 2016 LocalDB, PostgreSQL 16.2 and the Microsoft ODBC driver 17, so the live passes ran |
| Suite | one full run in seven parts: 2,637 tests passed, 0 failed, 46 skipped or reported as a warning, each for a recorded reason |
| Collector | Microsoft's `Code Coverage` collector through `dotnet test --collect`, the parts' Cobertura reports merged into one |

The seven parts are the ones the root `AGENTS.md` describes under *Agents run the suite in parts*, and between them every test in the repository ran once. That matters for reading the areas below: several engine subsystems are reached only by the NUnit fixtures and others only by the D4 coverage scripts, so a report built from fewer parts would understate whichever it left out. The three `DATAPHOR_TEST_` database variables matter as much: without them the device, connection and store figures fall.

## What these numbers mean, and what they do not

**A covered line is a line that ran. It is not a line whose result anything checked.** The collector marks a line green when execution reached it, and says nothing about whether a test looked at what came out. So read a high rate as *exercised* and never as *verified*; read a low rate as a real absence, which is the direction this report is for.

The suite's 135 passing coverage scripts are the clearest case of the difference. Eleven of them assert nothing at all, and the manifest records each as "no assertions": `Functions`, `LibraryFilesCoverage`, `LockAllocation`, `Register`, `RowAllocation`, `ScalarAllocation`, `SerializationDevices`, `TestGH37`, `Timing`, `Timings` and `Warnings`. Two exist to be timed, eight hold only comments and one is empty. Every line they execute is green in the tables below and nothing about it is checked.

Two more mechanical points. Line counts are not statement counts and are not comparable between builds, because the collector decides which lines are coverable and that moves with the code - compare *rates* between runs of the same build, not counts. And an area's rate is a weighted average over its files, so one large well-covered file can hide a wholly untested neighbour. *Wholly untested files*, below, names the files at 0 % wherever they sit.

An area below 25 % line coverage is a **gap** unless it has fewer than 200 coverable lines; below 50 % and not a gap it is **thin**. Areas are listed worst first by uncovered line count, so the biggest holes are the first a reader meets.

## Reproducing it

Build once, then run the parts with the collector added and merge them. Each `dotnet test` is its own command; the collector's arguments go before the `--`, which stays last.

```
dotnet build Dataphor.slnx
dotnet test Dataphor.slnx --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/part1a -- "NUnit.Where=class !~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.' || class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[^A-N]'"
dotnet test tests/DAE.Server.Tests --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/part1b -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[ABD-K]'"
dotnet test tests/DAE.Server.Tests --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/part1c -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.[L-N]'"
dotnet test tests/DAE.Server.Tests --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/part1d -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.Ca'"
dotnet test tests/DAE.Server.Tests --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/part1e -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.C(?!a)' && class != Alphora.Dataphor.DAE.Server.Tests.CoverageScripts"
dotnet test tests/DAE.Server.Tests --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/part2 -- "NUnit.Where=test =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.CoverageScripts\.(Script\.)?(?!Script$)[A-Ra-r]'"
dotnet test tests/DAE.Server.Tests --no-build --collect:"Code Coverage;Format=cobertura" --results-directory artifacts/coverage/part3 -- "NUnit.Where=test =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.CoverageScripts\.(Script\.)?(?!Script$)[^A-Ra-r]'"
python tools/coverage-report/coverage_report.py artifacts/coverage -o artifacts/coverage/report.md
```

**Point `-o` at a scratch file, not at this one.** The tool writes a whole document of its own, head included, so `-o docs/coverage-report.md` replaces everything above as well as the tables below - generate beside the collection as shown, then carry the generated half in under *Line coverage per assembly* and bring this head up to date by hand.

`artifacts/` is git-ignored, so a run leaves nothing in the tree. The tool's options, the area map it classifies against and its two boundary checks are documented in [tools/coverage-report/README.md](../tools/coverage-report/README.md).

The tool's `--json` option writes the same rolled-up numbers as a file for a later pass to diff against. Nothing checks one in: `artifacts/` is discarded and a generated data file does not belong in `docs/`. A second pass should therefore compare against the *rates* published here rather than hunt for this run's JSON, and write its own JSON only as a scratch file beside its own collection.

## What instrumentation did to the run

Every part passed under the collector, on this run and on the first one (2026-11-21, commit `f6200026`), with no case that failed only because it was being measured. The first run measured the cost: a part that took 5 m 13 s without the collector took 6 m 03 s with it, about 16 % more. `AbandonedClientProcessTest`, the case most likely to be disturbed because it times how long the server takes to notice a dead client, moved by 0.3 s, inside its ordinary spread.

Nothing here gates on a number, and nothing should.

## What changed since the last run

The last run was on 2026-11-21, at commit `f6200026`, with no database server. Engine line coverage was 66.0 % then and is 77.4 % now.

- **One gap is left, RealSQL**, at 0 %. The project owner withdrew the ticket for it on 2026-12-11: no user of RealSQL is known, and it is a candidate for deprecation rather than for coverage. Its 0 % is a measurement, not an open gap.
- **SQL translation went from 0 % to 90.5 %**, through the device translation goldens and the live device passes.
- **No area is thin any more.** Base utilities, device connections, libraries and upgrades, streams and the debugger all were.
- **No area fell.** One engine assembly did, `Alphora.Dataphor.DAE.Server.Hosting`, from 89.0 % to 88.7 %, while its coverable lines nearly doubled: the encrypted-connection code arrived in it.

Among the assemblies outside the engine, the configuration utility (`DAEConfigUtil`), `System.Platform` and `System.Internet` are barely reached. No test project covers the first, and much of what it does needs an elevated session.

## Line coverage per assembly

### Engine

| Assembly | Line coverage | Covered | Coverable |
|---|---:|---:|---:|
| Alphora.Dataphor | 68.1 % | 2,350 | 3,451 |
| Alphora.Dataphor.Windows | 62.9 % | 122 | 194 |
| Alphora.Dataphor.DAE | 78.1 % | 68,731 | 87,996 |
| AlphoraDataphorServer | 74.4 % | 8,713 | 11,709 |
| Alphora.Dataphor.DAE.Server.Hosting | 88.7 % | 508 | 573 |
| Alphora.Dataphor.DAE.SQLite | 64.5 % | 131 | 203 |
| **Total** | **77.4 %** | **80,555** | **104,126** |

### Also reported

Libraries, the client stack and the hosts. These are rolled up per assembly only; the area map covers the engine.

| Assembly | Line coverage | Covered | Coverable |
|---|---:|---:|---:|
| AlphoraDataphorCommon | 82.4 % | 380 | 461 |
| AlphoraDataphorClient | 58.7 % | 2,137 | 3,640 |
| Alphora.Dataphor.DAE.Client | 58.4 % | 2,922 | 5,001 |
| Alphora.Dataphor.DAE.Client.Provider | 49.9 % | 659 | 1,321 |
| Alphora.Dataphor.DAE.Client.Controls | 40.4 % | 5,615 | 13,900 |
| Alphora.Dataphor.DAE.NativeCLI | 58.8 % | 334 | 568 |
| Alphora.Dataphor.DAE.Host | 52.8 % | 191 | 362 |
| Alphora.Dataphor.Frontend.Server | 80.8 % | 4,166 | 5,157 |
| Alphora.Dataphor.Frontend.Client | 56.8 % | 3,071 | 5,407 |
| Alphora.Dataphor.Frontend.Client.WPF | 19.3 % | 186 | 964 |
| Alphora.Dataphor.Frontend.Client.Windows | 64.0 % | 7,579 | 11,838 |
| Alphora.Dataphor.DAE.Device.SQL | 71.2 % | 4,568 | 6,413 |
| AlphoraMSSQLDevice | 44.1 % | 1,002 | 2,273 |
| AlphoraPGSQLDevice | 31.7 % | 621 | 1,959 |
| Alphora.Dataphor.DAE.Device.Simple | 71.8 % | 293 | 408 |
| Alphora.Dataphor.DAE.Connection | 13.2 % | 22 | 167 |
| Alphora.Dataphor.DAE.Connection.ODBC | 50.0 % | 48 | 96 |
| Alphora.Dataphor.DAE.Connection.PGSQL | 95.5 % | 257 | 269 |
| System.Platform | 3.6 % | 14 | 390 |
| System.Internet | 11.4 % | 99 | 868 |
| System.Integration | 88.5 % | 262 | 296 |
| DAEServer | 100.0 % | 3 | 3 |
| DAEService | 100.0 % | 3 | 3 |
| D4Runner | 73.3 % | 222 | 303 |
| dataphor | 79.5 % | 2,997 | 3,770 |
| WindowsClient | 50.6 % | 40 | 79 |
| DAEConfigUtil | 1.6 % | 17 | 1,040 |
| Dataphoria | 42.7 % | 6,037 | 14,122 |
| Alphora.Shipping | 8.9 % | 16 | 179 |
| Alphora.Dataphor.DAE.MSSQL | 79.0 % | 64 | 81 |
| Alphora.Dataphor.DAE.PGSQL | 82.8 % | 53 | 64 |
| **Total** | **53.9 %** | **43,878** | **81,402** |

## Engine areas

| Area | Line coverage | Covered | Coverable | Uncovered | Verdict |
|---|---:|---:|---:|---:|---|
| Plan nodes | 76.1 % | 19,043 | 25,033 | 5,990 | covered |
| Runtime values | 67.5 % | 7,230 | 10,719 | 3,489 | covered |
| D4 language | 82.8 % | 10,245 | 12,378 | 2,133 | covered |
| Server and sessions | 79.3 % | 6,779 | 8,545 | 1,766 | covered |
| Schema | 78.6 % | 6,414 | 8,161 | 1,747 | covered |
| Compiler | 86.8 % | 10,894 | 12,550 | 1,656 | covered |
| RealSQL | 0.0 % | 0 | 1,423 | 1,423 | gap |
| Catalog device and store | 84.9 % | 6,832 | 8,046 | 1,214 | covered |
| Base utilities | 69.5 % | 2,419 | 3,482 | 1,063 | covered |
| WCF services and contracts | 66.8 % | 1,135 | 1,700 | 565 | covered |
| Streams | 61.8 % | 714 | 1,156 | 442 | covered |
| Libraries and upgrades | 78.0 % | 1,509 | 1,935 | 426 | covered |
| Device connections (engine) | 80.4 % | 1,293 | 1,608 | 315 | covered |
| Application transactions | 81.2 % | 1,297 | 1,598 | 301 | covered |
| Native CLI (server side) | 77.6 % | 794 | 1,023 | 229 | covered |
| Security | 81.5 % | 582 | 714 | 132 | covered |
| SQL translation (engine) | 90.5 % | 933 | 1,031 | 98 | covered |
| Debugger | 92.6 % | 915 | 988 | 73 | covered |
| Server links | 85.6 % | 310 | 362 | 52 | covered |
| Engine errors and registration | 62.5 % | 70 | 112 | 42 | covered |
| Memory device | 91.7 % | 374 | 408 | 34 | covered |

## Wholly untested files

Every source file in an engine area that the run never entered, wherever it sits. An area's rate above is a weighted average over its files, so a file at 0 % inside a well-covered area appears in no other table here. Each row names the file's area and that area's rate: a zero inside an area already marked `gap` is expected, and a zero inside a `covered` one is the finding this section exists for. Files of fewer than 20 coverable lines are counted at the end rather than listed.

| File | Coverable | Area | Area rate |
|---|---:|---|---:|
| src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs | 771 | RealSQL | 0.0 % |
| src/engine/DAE/Language.RealSQL/RealSQLParser.cs | 632 | RealSQL | 0.0 % |
| src/engine/DAE/Runtime.Data/ObjectMarshal.cs | 183 | Runtime values | 67.5 % |
| src/engine/Base/MemoryUtility.cs | 161 | Base utilities | 69.5 % |
| src/engine/DAE/Runtime.Data/NativeMap.cs | 155 | Runtime values | 67.5 % |
| src/engine/DAE/Runtime.Data/NativeRowMap.cs | 130 | Runtime values | 67.5 % |
| src/engine/Server/Streams/FileStreamProvider.cs | 91 | Streams | 61.8 % |
| src/engine/DAE/Runtime.Instructions/ObjectNodes.cs | 48 | Plan nodes | 76.1 % |
| src/engine/DAE/Utility.cs | 28 | Engine errors and registration | 62.5 % |
| src/engine/DAE/Language.RealSQL/RealSQLKeywords.cs | 20 | RealSQL | 0.0 % |

Another 6 wholly untested files of fewer than 20 coverable lines each, 65 lines between them, are not listed.

## Gaps, file by file

### RealSQL - 0.0 % of 1,423 lines

| File | Line coverage | Covered | Coverable |
|---|---:|---:|---:|
| src/engine/DAE/Language.RealSQL/RealSQLCompiler.cs | 0.0 % | 0 | 771 |
| src/engine/DAE/Language.RealSQL/RealSQLParser.cs | 0.0 % | 0 | 632 |
| src/engine/DAE/Language.RealSQL/RealSQLKeywords.cs | 0.0 % | 0 | 20 |

## Excluded from the area rollup

Counted by the collector, deliberately left out of the areas: not a gap, never ticketed.

| Paths | Files | Coverable | Reason |
|---|---:|---:|---|
| `artifacts/` | 1 | 1,154 | generated source; the CoreWCF operation-invoker generator writes into artifacts/obj/ |
