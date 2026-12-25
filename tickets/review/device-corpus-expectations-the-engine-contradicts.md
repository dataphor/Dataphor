description: The tests that run Dataphor against real SQL Server and PostgreSQL databases included old recorded answers that disagree with Dataphor itself, and checks that could not run because of typing mistakes in them. The mistakes are repaired, the old answers are kept on record as expected differences, and the tests and documentation now say that Dataphor's own answer wins.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceGuidMapProbe.cs, tests/DAE.Server.Tests/DeviceMapComparison.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, AGENTS.md, docs/users-guide/dataphor-service.md, docs/modernization-plan/known-defects.md, docs/architecture/devices/postgresql-device.md
difficulty: medium
----
Decided by the owner, recorded 2026-12-24: *"Go primarily with what the implementation does, then with what seems most reasonable and least likely to break an existing application."* The rule is in `docs/modernization-plan.md`, WS3, the bullet *Where a device-coverage check and the engine disagree, the engine's answer is the specification*.

No engine or device behaviour changed: in `libraries/` only comments did. No recorded expected value was edited.

The *device-coverage corpus* is the table of checks in `InsertDeviceCase.d4`, one row per check. `LiveDeviceTest` (SQL Server) and `LivePGSQLDeviceTest` (PostgreSQL) run it, and each holds the run's report to a list of regular expressions, `KnownFailureFamilies`.

## Measured result

| | Applies | Passes | Fails | Settled by the rule | `device-pushdown-comparison-and-order-semantics` | `feat-let-a-sql-device-key-a-binary-column` |
|---|---|---|---|---|---|---|
| SQL Server 2016 LocalDB | 962 | 905 | 57 (was 63) | 44 | 10 | 3 |
| PostgreSQL 16.2 | 936 | 879 | 57 (was 64) | 30 | 24 | 3 |

The failing ids are the ones the plan stage listed, on both servers. No test table was left in either database.

## What changed

**Thirteen checks repaired** (13 lines added, 13 removed, by a script that asserted each old text occurred once in its row). The ids are the ones a run reports; the comment in the file is one or two behind.

| Check | Repair | Now |
|---|---|---|
| 71 `Binary(String)`/1 | table name; the table is created with a 50-character text column; its drop statement | fails: needs a Binary key |
| 100 `Ceiling(Decimal)`/1 | `4.` to `4d` | passes |
| 366 `iEqual(Name,Name)`/1 | `GroupName(...)` to `Name(...)` | passes |
| 371 `iEqual(UserID,UserID)`/1 | `GroupName(...)` to `UserID(...)` | fails on its recorded answer |
| 568 `IsSpecial(Binary)`/1 | column `Boolean3` to `Boolean2`; a duplicated row removed | fails: needs a Binary key |
| 611 `LastIndexOf`/1 | missing quote, column case, table name | passes |
| 612 `LastPos`/1 | the same three | fails on its recorded answer |
| 893 `ToByte(String)`/5 | second drop of the same table removed | passes on PostgreSQL; loses its transaction on SQL Server |
| 918 `ToGuid(String)`/2 | missing quote | fails on its recorded answer |
| 955 `ToMoney(Decimal)`/1 | stray comma in a number | fails on its recorded answer; does not apply to PostgreSQL |
| 1001 `ToTime(String)`/1 | `23,12,56` to `23:12:56` | passes |
| 1003 `ToVersionNumber(String)`/1 | `1,2,3` and `1,2,14` to dots | passes |
| 1182 `IsLetter(String)`/1 | table name | passes |

**Failure families.** `DeviceCoverageCorpus` gained `EngineAnswerRule` (the plan section, used as an owner) and `SettledFailureFamilies` (the 27 checks both devices fail, each with a reason). Each fixture spreads that list into its own. The tuple's first element is `Owner`. The patterns that matched nothing are gone, and the remarks on both lists are rewritten around the table above.

**Empty search text.** One accepted-tradeoff `NOTE:` on `MSSQLPos`, one above `System.LastIndexOf` in the PostgreSQL `SystemCatalog.d4`, and the comments that waited for a ruling point at them. The user's guide has a paragraph on it, after the one on how a SQL Server collation compares text.

**Documents.** `AGENTS.md`, the user's guide and K54 carry the new totals and the rule. `docs/architecture/devices/postgresql-device.md` lost the words "with a ticket each", which are no longer true of the failures it points at.

## Beyond the ticket

- `ToLong` (945, 946, 949, 950) has a pattern of its own on SQL Server, and the shared one is limited to `ToInteger`. One pattern over both would have stayed satisfied if the `ToLong` four stopped failing.
- The twelve checks that lose their transaction carry an accepted-tradeoff `NOTE:` in `LiveDeviceTest`, so that reshaping the harness is not proposed again.
- **A difference this work turned up.** SQL Server's `money` keeps four decimal places, so `ToMoney(-0.32769)` is -0.3277 there and unrounded in the engine. Check 955 cannot show it, because its recorded answers are rounded to two places. It is appended to `tickets/backlog/debt-device-values-are-only-compared-inside-the-database`, which owns that class, and the comment on 955 names it. It was measured by running the device's conversion in `sqlcmd`, not through the device.

## How it was checked

Filters used, all on `tests/DAE.Server.Tests` with `--no-build` after `dotnet build Dataphor.slnx`:

- `FullyQualifiedName~LiveDeviceTest` with `DATAPHOR_TEST_MSSQL` set: 24 passed, 1 skipped.
- `FullyQualifiedName~LivePGSQLDeviceTest` with `DATAPHOR_TEST_PGSQL` set: 33 passed, 1 skipped.
- `FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|(FullyQualifiedName~ParserRoundTripCorpusTest&Name~InsertDeviceCase)`: 18 passed. No golden file moved.

The one "skipped" case in each live fixture is the corpus case itself. It reports its result as a warning when the run is what the fixture recorded, and that is its passing state.

A script applied every pattern to every failure line of both reports. Each failure is claimed by exactly one pattern, and each pattern claims exactly the checks its comment names. The exceptions are 388, 423 and 659 on PostgreSQL, which no pattern claims: they belong to `device-pushdown-comparison-and-order-semantics`, whose families this ticket was told to leave alone. The fixture's remarks name them.

The engine's side of each settled family was read from a bare engine with `dataphor d4 run --in-process`. That gave the two outer joins (431, 552) an exact reason: the engine agrees on the five matched rows and leaves `Integer1` nil in the two unmatched ones, where the checks record the other side's value. PostgreSQL's `position()` was run directly for an empty pattern: 0 over a value and nil over nil, which the plan stage had only read.

The size check, the link check, the migration-notes check, the two D4 documentation checks and the path-hygiene check all pass. No migration note was added: nothing an application sees changes.

The figures are from the final build. An earlier PostgreSQL run failed twelve cases because the throwaway server was stopped partway through it; two complete runs against a restarted server passed.

## Tests added

None. The corpus is the test: seven of its checks now pass on PostgreSQL and six on SQL Server that could not before, and the shared family list is what it is held to.

## For the reviewer

- Read the thirteen-line diff of `InsertDeviceCase.d4` for one thing: that no expected answer moved. The closest calls are 568, where the removed row is an exact copy of the one before it, and 100 and 955, where a number is written differently and has the same value.
- The PostgreSQL fixture now asserts patterns for failures it had only reported before (57, 58, 170, 250, 371, 431, 552, 558-561, 612, 918). They come from the engine's answers rather than the server's, so they should hold on CI's PostgreSQL 14, but only 16.2 was measured. The same goes for 371, 612, 918 and 955 on CI's newer LocalDB. The first CI run is the proof.
- The totals are written in three places per device: the fixture's remarks, `AGENTS.md` and the user's guide.
