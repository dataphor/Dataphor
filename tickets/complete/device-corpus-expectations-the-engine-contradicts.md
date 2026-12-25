description: The tests that run Dataphor against real SQL Server and PostgreSQL databases included old recorded answers that disagree with Dataphor itself, and checks that could not run because of typing mistakes in them. The mistakes are repaired, the old answers are kept on record as expected differences, and the tests and documentation now say that Dataphor's own answer wins.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceGuidMapProbe.cs, tests/DAE.Server.Tests/DeviceMapComparison.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, AGENTS.md, docs/users-guide/dataphor-service.md, docs/modernization-plan/known-defects.md, docs/architecture/devices/postgresql-device.md
difficulty: medium
----
# Device-coverage checks that disagree with the engine: settled

The owner's rule, recorded 2026-12-24 in `docs/modernization-plan.md` (WS3, *Where a device-coverage check and the engine disagree, the engine's answer is the specification*), is applied. The *device-coverage corpus* is the table of checks in `InsertDeviceCase.d4`, which `LiveDeviceTest` runs against SQL Server and `LivePGSQLDeviceTest` against PostgreSQL.

- Thirteen checks whose own text could not run are repaired. No recorded answer changed.
- Twenty-seven checks that record an answer the engine does not give fail on both devices. They are listed once, each with its reason, in `DeviceCoverageCorpus.SettledFailureFamilies`; each fixture adds its own.
- The answers the devices give when searching for an empty piece of text stay as release 3.1 gave them. Accepted-tradeoff `NOTE:` comments and a paragraph in the user's guide say so.
- No engine or device behaviour changed, so there is no migration note.

| | Applies | Passes | Fails | Settled by the rule | `device-pushdown-comparison-and-order-semantics` | `feat-let-a-sql-device-key-a-binary-column` |
|---|---|---|---|---|---|---|
| SQL Server 2016 LocalDB | 962 | 905 | 57 (was 63) | 44 | 10 | 3 |
| PostgreSQL 16.2 | 936 | 879 | 57 (was 64) | 30 | 24 | 3 |

## Review findings

**Checked, with nothing found**

- *The thirteen repaired checks*, read as a word-level diff. No expected answer moved. In 955 the repaired number is in the answer column, but `-$2147483,648.00` could not be read as a number at all and its input, `-2147483648.0`, leaves one reading. The row removed from 568 is an exact copy of the one before it.
- *The failure lists.* A script written for this review applied every pattern to every failure line of both runs. Each pattern claims exactly the ids its comment names and no failure is claimed twice. Only 388, 423 and 659 on PostgreSQL are unclaimed, as the fixture's remarks say.
- *The settled verdicts*, sampled on a bare engine with `dataphor d4 run --in-process`: day of week, right shift, `LastPos`, `LastIndexOf`, `ToInteger` and `ToLong` of a fraction, `ToString` of a Boolean, a Decimal and a Money, `UserID` equality, and `Pos` and `LastIndexOf` for an empty pattern. All agree with what the fixtures record. The outer joins, `Avg(Integer)`, `ToGuid` and `NameFromGuid` were not re-run.
- *The user's guide on empty search text.* The PostgreSQL maps it describes are the same text in the 3.x source, and `LastIndexOf` on SQL Server answers -1 (run in `sqlcmd`), so the guide is right to name only `Pos` and `IndexOf` there.
- *Counts and references.* The totals agree in the fixtures, `AGENTS.md` and the user's guide. Nothing still points at this ticket as an open question.
- *Leftovers.* Neither database holds a check's test table after its run.
- *Source hygiene.* Line endings and byte-order marks are unchanged in every file.

**Minor, fixed here**

- The `NOTE:` in the PostgreSQL `SystemCatalog.d4` covered `LastIndexOf` and `LastPos` only. `SQLDevice.Pos` and `SQLDevice.IndexOf` in the same file also differ from the engine for an empty pattern, and the guide says so, but nothing in the code recorded that as decided. The note names them now.

**Major:** none, so no ticket was filed. The one real difference this work turned up, SQL Server's `money` keeping four decimal places, was already appended to `debt-device-values-are-only-compared-inside-the-database`, which owns that kind of loss.

**Tripwires:** none new. The PostgreSQL fixture already carries a `NOTE:` that its totals are written in three places which have to move together.

**Tests:** none added or cut. The corpus is the test, and the shared list is what it is held to.

**Not proved here:** only SQL Server 2016 LocalDB and PostgreSQL 16.2 were measured. CI's LocalDB and its PostgreSQL 14 meet the new patterns for the first time on the next push.

## What was run

`dotnet build Dataphor.slnx`: 0 errors. Then one set on `tests/DAE.Server.Tests`, as three processes side by side, about 2.6 minutes in all:

- `LiveDeviceTest`, with `DATAPHOR_TEST_MSSQL` set: 24 passed, 1 skipped.
- `LivePGSQLDeviceTest` and `PGSQLStatementSavepointTest`, with `DATAPHOR_TEST_PGSQL` set: 50 passed, 1 skipped.
- The neighbours, with `DATAPHOR_TEST_MSSQL` set: both device translation golden fixtures, `ParserRoundTripCorpusTest`, `MetadataTagNameTest`, `MSSQLVersionMatrixTest`, `MSSQLDiscardedTransactionTest`, and the `LibraryRegistrationCorpusTest` cases for the SQL devices and test libraries: 712 passed, 21 skipped.

The skipped case in each live fixture is the corpus itself, which reports the recorded result as a warning. All three processes exited 0. The documentation checks (page size, links, migration notes, D4 examples, quoted source) and the path-hygiene check pass.
