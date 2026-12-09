description: A column holding a time of day in a PostgreSQL database could be written but not compared, so any part of an application that used one failed. The fifteen pieces of SQL the PostgreSQL support generates for times have been corrected, and such a column is now also recognised when the device adopts a database it did not create.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.sql, libraries/PGSQLDevice/Source/Device.PGSQL/PostgreSQLDevice.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/DeviceColumnTypeMappingTests.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/goldens/devices/PGSQL/Query.Restrict.Time.sql, tests/goldens/devices/PGSQL/Query.Extend.Time.sql, tests/goldens/devices/MSSQL/Query.Restrict.Time.sql, tests/goldens/devices/MSSQL/Query.Extend.Time.sql, docs/users-guide/dataphor-service.md, docs/architecture/devices.md, docs/migration-notes/devices-and-connections.md, docs/migration-notes/devices-and-connections/adopting-an-existing-schema.md, docs/migrating-to-4.0.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
repro: verified
difficulty: medium
----
## What landed

The decision the fix ticket left open was taken the way it recommended: **the column stays `time` and the translations were rewritten for `time`.** No column type moved, so no deployment's tables move and `tests/goldens/devices/PGSQL/Table.AllTypes.sql` still says `"Clock" time not null`.

Three arms.

**The fifteen translations** in `libraries/PGSQLDevice/Source/SystemCatalog.d4`, each replaced exactly as the fix ticket's table specified. A comment above the `System.Time` block now says what the type is, that the maps are therefore written for `time`, and that the `1900-01-01` timestamp shape belongs to a representation this device abandoned in 2009 - so the next reader does not reintroduce one. `SystemCatalog.sql` is unchanged except for a comment above `DAE_DTTimePart` recording that nothing calls it any more, that it keeps its `timestamp` return type deliberately, and that narrowing it would stop the device starting against every database it had ever run against (`create or replace function` cannot change a return type; `EnsureOperators` runs the whole script at every start). The three `DAE_DTWrite*` functions stay and go on serving `System.DateTime`.

**The reconciliation arm** in `PostgreSQLDevice.cs`: `time` and `time without time zone` are in `ShouldIncludeColumn` and resolve `System.Time` in `FindScalarType`. Both deliberately-absent comments were rewritten; only `time with time zone` and `timestamp with time zone` remain excluded, and the paragraph listing which spellings a PostgreSQL server actually reports gained `time without time zone` and `time`.

**Documentation**, in the four places the fix ticket named, plus two it did not: `docs/migrating-to-4.0.md` (its list of pages carrying a `nothing literal` entry needed the new page, and its counts went from nineteen entries on ten pages to twenty on eleven) and `AGENTS.md` (see *What the corpus does not cover* below). `tools/docs-migration-notes/pages.tsv` carries the two new entries and the two re-keyed ones. `python tools/docs-size-check/check_size.py`, `python tools/docs-migration-notes/check_notes.py`, `python -m unittest discover -s tools/docs-migration-notes` and `python tools/docs-link-check/check_links.py docs` are all clean.

## The after-picture, measured

PostgreSQL 16.2, a trust-authentication cluster from the installed binaries on port 15432. Two routes, both run: the generated SQL read with `D4ToSQL` and executed directly against a `time` column with `psql`, and the same expressions run end to end through `dataphor d4 run --in-process` over a live PostgreSQL device holding a four-row table of `Time`, `DateTime`, `TimeSpan`, `String`, `Integer` and `Long` columns.

The oracle used for the end-to-end route is **the engine's own answer**: for each map, the same expression was evaluated over the device table and over a `System.Temp` table holding the same rows, and the two tables compared with `=`. That is the right oracle for a pushed-down operator and it is stronger than reading values by eye. All fifteen agree.

| D4 | Generated SQL now | Agrees with the engine |
|---|---|---|
| `T1 = Time(11, 1)` | `"T1" = make_time(11, 1, 0)` | yes |
| `T1 = Time(23, 59, 59)` | `"T1" = make_time(23, 59, 59)` | yes |
| `Time.AsString(Note)` | `("Note")::time` | yes |
| `ReadAsString(T1)` | `to_char("T1", 'FMHH12:MI:SS AM')` | yes |
| `WriteAsString(T1, Note)` | `("Note")::time` | yes |
| `Time.Ticks(L)` | `('00:00:00'::time + ((("L" / 10000000) % 86400) \|\| ' s')::interval)` | yes |
| `WriteTicks(T1, L)` | the same with the second operand | yes |
| `T1 - T2` | `(extract(epoch from (("T1") - ("T2"))) * 10000000)` | yes |
| `T1 - Span` | the former string with the `::timestamp` cast removed | yes |
| `ToTime(Note)` | `("Note")::time` | yes |
| `ToString(T1)` | `to_char("T1", 'FMHH12:MI:SS AM')` | yes |
| `WriteHour(T1, N)` | `(("T1") + (("N" - date_part('h', "T1")) \|\| ' h')::interval)` | yes |
| `WriteMinute(T1, N)` | the same with `'m'` | yes |
| `WriteSecond(T1, N)` | the same with `'s'` | yes |
| `TimePart(Stamp)` | `(("Stamp")::time)` | yes |

The unchanged maps were checked the same way and also agree: `ReadHour`, `ReadMinute`, `ReadSecond`, `ReadTicks` and `iAddition(Time, TimeSpan)` - the last including the wrap at midnight, which PostgreSQL performs in both directions as the engine does.

**The rendering choice is worth a reviewer's attention.** `to_char({0}, 'FMHH12:MI:SS AM')` rather than a plain cast, because the engine renders a `Time` with `DateTime.ToString("T")`: `Time(11,1,1)` is `11:01:01 AM`, `Time(0,0,0)` is `12:00:00 AM`, `Time(12,0,0)` is `12:00:00 PM`, `Time(14,30,45)` is `2:30:45 PM`, `Time(23,59,59)` is `11:59:59 PM`. `to_char` with that format reproduces all five, measured. `"T"` is culture-dependent, so these two maps assume the English AM/PM form, exactly as the SQL Server device's hand-built `ToString(Time)` already does; there is a `NOTE:` at the site saying so.

## The live corpus: the Time family has gone, and two others came into view

`LivePGSQLDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer` **now reports no Time failure at all**, where it reported eight. The fix ticket expected `KnownFailureFamilies` to become empty and the case to be converted to assert that the script runs to the end. **That premise was wrong and the conversion was not made.** Draining the Time family did what the fixture's own remarks predicted it would: the Time error was the corpus's first server-side failure, so the engine's rollback used to discard every result row written before it, and with no server-side failure left two families are reported that were not visible before. So `KnownFailureFamilies` now carries two entries instead of one, each pointing at the ticket that owns it:

- case 70, the keyless table of `Binary`, refused at compile time - `bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device`;
- cases 1017 and 1018, `System.UserID compared sensitively` - `device-pushdown-comparison-and-order-semantics`.

Two cases the earlier measurement expected back did **not** come back: 706 and 707, the ordering family. They pass on this cluster, whose `initdb` locale is `English_United States.1252`; they were measured on PostgreSQL 18.7 in a container, which is where the `UserID` family was first seen too, so the remarks now read the ordering family as server- or collation-dependent rather than fixed. The fixture's shape is unchanged: it still fails loudly if a recorded family is missing or if the corpus runs clean.

The case is reported by `dotnet test` as **Skipped** rather than Passed, because its success path is `Assert.Warn` and the VSTest adapter maps an NUnit warning that way. That is pre-existing and the SQL Server sibling does the same.

## What the corpus does not cover - please read this before trusting any green run

Measuring the corpus turned up something the fix ticket did not know and that changes what a green run means. **No operator case is applicable to a SQL device, so none has ever run.** Measured 2026-12-09 by driving the corpus by hand through `dataphor d4 run --in-process` so that each result row committed, then reading the tables with `psql`:

- `DeviceCase` holds 1,184 rows, 1,062 enabled: 252 of `Type` = `Type`, 810 of `Type` = `Operator`.
- `ApplicableDeviceCases` after `PrepareApplicableDeviceCases('TestDevice')` holds 210 rows, every one a `Type` case. Not one `Operator` case.
- `DeviceCaseResults` then holds 210 rows, 3 `Failed`.

The site is the operator arm of `PrepareApplicableDeviceCases` in `tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4`: its last join is natural and so joins on `Name`, where the accumulated relation's `Name` is the engine's generated operator name (`System.Time.ReadAsString0000000256`) and `DeviceCase.Name` is the corpus's own mangled spelling (`System.Time.ReadAsString_System_Time_`). They never match. The type half matches because a type case's `Name` is the scalar type's name exactly, which is what makes 210 cases appear and hides the hole.

That is why this ticket measured its fifteen maps by hand rather than leaning on the corpus, and it is why the Time family was eight *type* cases and no operator case. **It was filed as a second arm on `tickets/fix/debt-the-device-corpus-loses-the-results-before-its-first-failure`** (that ticket already owns `Logic.d4`, the site-claim grep found it, and its third lead - "check that it has a row per applicable case" - would be satisfied by 210 rows while 810 cases stayed unrun). No new ticket was filed. The arm also records what to expect when the operator cases do start running, including the two findings below.

`AGENTS.md`'s PostgreSQL-fixture bullet and the user's guide both said the pass runs 1,180 cases; both now say what it actually runs and what that proves.

## Two findings about *other* code, both verified, neither fixed here

Both are recorded in the arm named above; they are repeated here because a reviewer should not have to find them.

- **The corpus's own `System.Time.ReadAsString` expectation disagrees with the engine, on every device including the in-memory one.** It expects `"11:01:00"` for `Time(11,1,1)`, `"12:32:32"` and `"23:59:59"` - a twenty-four-hour form, and the first does not even match its input - where the engine gives `11:01:01 AM`, `12:32:32 PM` and `11:59:59 PM`. Reproduced by hand through a live device: the device returns the engine's answer and the stored expectation is what differs. The project's rule forbids editing a corpus expectation, and settling which of the two is the specification is not this ticket's to settle, so nothing was changed. It is invisible today only because the case never runs.
- **The SQL Server device's `System.Time` string maps are wrong against the engine.** Verified on SQL Server 2016 LocalDB: `System.Time.ReadAsString` translates to `Convert(varchar, <datetime>)`, which gives `Jan  1 1900  2:30PM` for `Time(14,30,45)` where the engine gives `2:30:45 PM`; and the hand-built `System.ToString(System.Time)` gives `0:00:45 AM` for `Time(0,0,45)` where the engine gives `12:00:45 AM`, because its hour arm tests `DatePart(hh, …) > 12` and renders the midnight hour as `0`. Out of scope here - different device, different `SystemCatalog.d4`, and the first of the two is now pinned by `tests/goldens/devices/MSSQL/Query.Extend.Time.sql`, which is where a fix for it will show up. **Read that golden**: it is the first time the SQL Server device's `Time` translations have been pinned anywhere, and it pins behaviour that is wrong, deliberately, because a golden records what the device does.

## One tripwire parked

`libraries/PGSQLDevice/Source/SystemCatalog.d4`, at the unchanged `iAddition(System.Time, System.TimeSpan)` map: `Time(0, 0, 0)` plus a *negative* `TimeSpan` raises `Ticks must be between DateTime.MinValue.Ticks and DateTime.MaxValue.Ticks` in the engine, where the same expression pushed to the server returns the wrapped time. The engine is the side that cannot do it, the map is untouched by this ticket, and what a D4 `Time` means at the bottom of its range is an engine question - so it is a `NOTE:` at the site rather than a ticket. Everything else about that map agrees.

## Tests, and what each one verifies

| Test | What it verifies |
|---|---|
| `DeviceTranslationGoldenTests` case `Query.Restrict.Time` (`AllTypes where Clock = Time(11, 2, 1)`) | the generated SQL for the `Time` selector inside a restriction - the shape the defect showed in. Needs no server. One golden per device: `tests/goldens/devices/{PGSQL,MSSQL}/Query.Restrict.Time.sql` |
| `DeviceTranslationGoldenTests` case `Query.Extend.Time` (`AllTypes add { ReadHour(Clock) H, ReadAsString(Clock) S, WriteHour(Clock, ID) W, TimePart(Stamp) T, ToTime(Note) V }`) | the five maps a restriction never reaches - a component read, the rendered string, a write accessor, the `Time` part of a `DateTime`, and the `String` conversion. Needs no server, which matters because CI has no guaranteed PostgreSQL and because no operator case of the live corpus runs. Same two goldens |
| `DeviceColumnTypeMappingTests`: `ColumnTypeCase.Mapped("time without time zone", "System.Time")` replacing `Excluded(...)`, and `Mapped("time", "System.Time")` added beside it | both switch arms of the reconciliation half, for both spellings. Needs no server. The bare `time` case is the one the fix ticket did not ask for; the list's own stated convention is to record a spelling a server normalizes away (it already does so for `timestamp`), and both switches now have an arm for it |

No other test was added. The two switch arms owe nothing more, and nothing was added for anything a golden or the live fixture already covers.

## What I ran

Build first, then targeted tests only, with the cluster up:

```
dotnet build Dataphor.slnx
DATAPHOR_UPDATE_DEVICE_GOLDENS=1 dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests"
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~DeviceColumnTypeMappingTests"
```

83 passed, 1 skipped (the corpus case's warning, above), 0 failed. The goldens-update run always fails by design; it wrote 30 files per device and deleted none, and the four new ones were read before being kept. No pre-existing failure was met.

## For the reviewer

The ring one wider, and why it is small: the diff touches one device library, two test files and documentation. No engine code, no shared `SQLDevice` code, no build or test infrastructure - so the part commands are not called for.

- `LivePGSQLDeviceTest`, `PGSQLDeviceTranslationGoldenTests`, `MSSQLDeviceTranslationGoldenTests`, `DeviceColumnTypeMappingTests` (this ticket's set), plus the other `PGSQL` fixtures a device-library change could disturb: `PGSQLStoreContractTests` and `PGSQLStoreEnsureDatabaseTest`. `--filter "FullyQualifiedName~PGSQL|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~DeviceColumnTypeMappingTests"` covers it.
- The D4 coverage scripts run on the in-memory device and see no SQL device, so no coverage script covers a line this diff touches. If you want one engine-area script anyway, there is no `Time` area to run - the engine's `Time` operators are untouched.
- To re-measure the live half: `initdb` a trust-authentication cluster from `C:\Program Files\PostgreSQL\16\bin` on a spare port (Docker does not answer on this machine), then set `DATAPHOR_TEST_PGSQL`. About 10 s to make the cluster and 20 s for the fixture.

Three things to look at rather than run:

- the two new MSSQL goldens, for the reason in *Two findings* above;
- whether `KnownFailureFamilies` carrying two entries instead of becoming empty is the right call, given the fix ticket asked for the opposite - the measurement is in the fixture's remarks and the reasoning is above;
- whether the second arm appended to `debt-the-device-corpus-loses-the-results-before-its-first-failure` belongs there or deserves a ticket of its own. It is a bigger hole than this ticket's own defect was.

Two files are LF in the working tree where `core.autocrlf` would give CRLF - `docs/migrating-to-4.0.md` and `tickets/fix/debt-the-device-corpus-loses-the-results-before-its-first-failure.md`. Both were LF before this ticket touched them and their endings were preserved deliberately; `git diff` warns about them, and the warning is not new.
