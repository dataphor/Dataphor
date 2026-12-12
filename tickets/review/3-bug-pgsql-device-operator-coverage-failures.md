description: Comparing two pieces of text while ignoring their capitalisation gave the wrong answer when the comparison was handed to a PostgreSQL database. It folds case properly now, and the record of which remaining test failures belong to whom has been re-measured and re-attributed.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/goldens/devices/PGSQL/Query.Restrict.CompareText.sql, tests/goldens/devices/MSSQL/Query.Restrict.CompareText.sql, tests/DAE.Server.Tests/LiveDeviceTest.cs, docs/migration-notes/devices-and-connections/the-postgresql-device.md, tools/docs-migration-notes/pages.tsv, docs/users-guide/dataphor-service.md, docs/modernization-plan.md, AGENTS.md, tickets/fix/bug-mssql-device-operator-coverage-failures.md
----
# The PostgreSQL device's CompareText folds case, and the corpus record is re-attributed

## What changed

One map in `libraries/PGSQLDevice/Source/SystemCatalog.d4`. D4 has two text comparisons: `iCompare` and its relatives are ordinal and case-sensitive, and `CompareText` is ordinal *ignoring case* (`StringCompareTextNode` is `String.Compare(..., StringComparison.OrdinalIgnoreCase)`, and `tests/libraries/TestFramework.Coverage.Scripts/Documents/Globalization.d4` states the rule and pins it on the engine). The device mapped `System.CompareText(System.String, System.String)` onto `SQLDevice.SQLCompare` - the plain comparison, which the database answers with its own collation - so a `CompareText` the device evaluated did not ignore case at all.

| | was | is now |
|---|---|---|
| the map | `class "SQLDevice.SQLCompare"` | `Storage.TranslationString = "(case when lower({0}) = lower({1}) then 0 when lower({0}) < lower({1}) then -1 when lower({0}) > lower({1}) then 1 else null end)"` |
| the SQL, column against column | `case when "T1"."String1" = "T1"."String2" then 0 when ... < ... then -1 when ... > ... then 1 else null end` | the same case expression with `lower(...)` on each side of each comparison |
| the SQL, column against a literal | the same, with `'ALPHORA'` | `lower("T1"."Name") = lower('ALPHORA')`, and so on |

Both shapes were read off a live PostgreSQL 16.2 server with `D4ToSQL('<device>', '<query>')`. The translation string is `SQLCompare`'s own case expression, including its `else null`, so nil propagation is unchanged - measured: `CompareText(String1, nil)` is nil for every row, on the device as in the engine.

**Check 101 of the device-coverage corpus, measured on a table held on the device, against the same expression in the engine.** The corpus's five rows are the first three columns; the device column is what this ticket changed.

| expression | device before | device after | engine | check 101 expects |
|---|---|---|---|---|
| `CompareText("", "")` | 0 | 0 | 0 | 0 |
| `CompareText("Dataphor", "Dataphor")` | 0 | 0 | 0 | 0 |
| `CompareText("Alphora", "ALPHORA")` | **-1** | **0** | 0 | 0 |
| `CompareText("Dataphor", "Alphora")` | 1 | 1 | 3 | 1 |
| `CompareText("Alphora", "Dataphor")` | -1 | -1 | -3 | -1 |

Check 101 passes now. The engine column is why the ticket said the magnitude is not this device's business: the engine returns the character difference, the corpus records the sign, and no change to this map can satisfy both. Nothing was edited in the corpus.

## Three things a reviewer should check first, because they are judgement calls rather than transcriptions

- **`lower()` rather than a collation or a C# operator class.** A `Storage.TranslationString` keeps the fix as catalog data: no new registered D4 class name, nothing added to `GetClasses()`, and the same mechanism nine other maps in that block already use. The alternatives were a non-deterministic ICU collation created in the database (PostgreSQL 12+, but it would have to be installed by `SystemCatalog.sql`, which `EnsureOperators` runs at every device start, and a non-deterministic collation is refused in several positions) and a `PostgreSQLDevice.PostgreSQLCompareText` class mirroring `SQLCompare`. The cost of the chosen form is the column's own index: a `NOTE:` at the site says so and names the expression index that gets it back. Nothing in the repository indexes on `CompareText`.
- **A literal and a parameter were both checked, because `lower(<parameter>)` is the shape that could have failed.** A restriction whose right side is a D4 variable is pushed to the device with the variable as a query parameter (`TranslateStackReference` in `libraries/SQLDevice/Source/SQLDevice.cs`). Measured on 16.2: `Diagnostics.ShowPlan` shows the `RestrictNode` carrying `CompareText(.String1, .LW)` with `DeviceSupported="True"`, and executing it finds the rows - so the parameter form is accepted, not just the inlined literal.
- **The ticket's own table has one wrong cell, and it does not change the conclusion.** It gives the engine's answer for `CompareText("Alphora", "Dataphor")` as `-1`; measured, the engine gives `-3` (`String.Compare` with `OrdinalIgnoreCase` uppercases, so `'A'` against `'D'` is `65 - 68`). The device gives `-1` and the corpus expects `-1`, so the row was never the defect; only the ticket's engine column was off.

## Use cases to test, validate and exercise

Everything below was run. Re-measuring the live half needs a scratch PostgreSQL cluster; *Reproducing it* has the commands.

**The new fixture case is the reproduction, and it was run against the pre-fix device.** `LivePGSQLDeviceTest.TheDeviceComparesTextIgnoringCase` writes one row - `"Alphora"` beside `"ALPHORA"` - to a table on the device under test and compares the device's `CompareText` over the two columns with what the engine answers for the same pair. Against the pre-fix `AlphoraPGSQLDevice.dll` dropped into `artifacts/layout/debug/Libraries/PGSQLDevice/` it fails with *the device answered "-1" where the engine answers "0"*; with the fix it passes in about 45 ms. The expectation is read from the engine as the case runs rather than written in C#, for the reason the Guid and rendering cases beside it give at length: a value in C# would be a second oracle beside the corpus.

**One pair, deliberately.** The magnitude is not pinned here (the engine's 3 against the device's 1 is the corpus's and the engine's disagreement, not this device's), and neither is the ordering of two strings that differ by more than case - see the known gaps. A pair differing only in case is the one comparison where no collation and no sign convention excuses a difference.

**The golden half of the pair.** `DeviceTranslationGoldenTests` gained the shared case `Query.Restrict.CompareText` (`Employee where CompareText(Name, "alphora") = 0`), with `tests/goldens/devices/PGSQL/Query.Restrict.CompareText.sql` and the SQL Server one new. This is the guard the live case needs rather than either half alone, for the reason `Query.Extend.Guid` states at its own site: without a golden saying the device really does push the comparison into the server, a device that quietly stopped translating `CompareText` would pass the live case against itself, because the engine's answer is what that case compares against. The SQL Server golden records that device's **unfolded** shape, which is an arm of `bug-mssql-device-operator-coverage-failures` and is now visible without a SQL Server.

**The corpus roll-up, re-measured against PostgreSQL 16.2.** 936 applicable (210 Type, 726 Operator), **770 pass and 166 fail (3 Type, 163 Operator)** - one more passing than before, and that one is check 101. Every other prediction in the ticket held: 120, 709, 990, 991 (the rendering ticket), 227 and 993 (the Guid ticket) and 101 (this one) are the seven that have flipped out of the original 66, and **59 of the 66 remain**, every one of them under a blocked ticket or an already-owned family. The 62 non-cascade failures are 59 operator plus the 3 type ones (70, 1017, 1018), and the ids match the ticket's table exactly.

Family counts from the run, off the `Device Case ... failed` lines: 104 *No transaction in progress*, 19 range-overflow *failed to throw*, 10 boundary/rounding *failed to throw*, 3 `ReadAsString`, 1 `ToString(Money)`, 1 `NameFromGuid`, 2 `GroupName`, 2 `UserID compared sensitively`, 1 keyless `Binary` - 143 of the 166, with 23 reaching the reader through the roll-up alone. 44 distinct messages.

**Targeted tests run** (project rule: implement runs the ticket's own tests and the ones covering the files changed, with a filter):

```
dotnet build Dataphor.slnx
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|Name=Globalization"
```

31 tests, 30 passed, 1 "skipped" - the corpus case, which reports its roll-up as an NUnit warning and which vstest renders as skipped. No failures, and nothing pre-existing surfaced, so `tickets/.pre-existing-error.md` was not written. `Globalization` is in the set because it is the coverage script that states the `CompareText` rule; it runs on the in-memory device and is untouched by this change, and it passes.

## Tests added

| test | what it verifies |
|---|---|
| `LivePGSQLDeviceTest.TheDeviceComparesTextIgnoringCase` | the reproduction: a `CompareText` the PostgreSQL device evaluates over two spellings differing only in case answers what the engine answers. Shown failing against the pre-fix assembly. |
| `DeviceTranslationGoldenTests` case `Query.Restrict.CompareText`, with one golden per device | that the device still *pushes* `CompareText` into the server, and the exact SQL it pushes - without which the live case above could pass against a device that had stopped translating the operator. Also records the SQL Server device's current shape for its own ticket. |

Nothing else was added. The map change needs no third test: there is no branching logic in it, and the corpus's check 101 is the third independent witness.

## The record half, which is the other half of this ticket

The ticket's last three TODOs were to bring the fixture's record up to date now that its two prereqs have landed. What was done:

- **`KnownFailureFamilies` no longer names this slug.** The one entry that did - the `failed to throw on ` pattern, 29 cases - was **split into two entries** because the ticket's own triage table gives its two halves to two different owners: 19 range-overflow cases (231, 462, 587, 866-869, 875-878, 888-891, 895-898) to `device-pushdown-comparison-and-order-semantics`, and 10 boundary-and-rounding cases (509, 724, 725, 770, 772, 773, 922, 923, 931, 932) to `device-corpus-expectations-the-engine-contradicts`. The union of the two patterns is the same 29 cases, so this is re-pointing and not pattern-adding; the ticket's instruction not to add patterns to shorten the failure list is respected - no failure that had no pattern has one now.
- **The `GroupName` family moved** from `test-pre-3-1-scripts-policy` to `device-corpus-expectations-the-engine-contradicts`, which is where the ticket's table puts cases 366 and 371 and which that blocked ticket claims in as many words (its arm two lists them, and its opening paragraph says the engine coverage-script ruling did not cover the device corpus).
- **The roll-up numbers were re-measured and rewritten** in the fixture's `<remarks>`, in `AGENTS.md` and in `docs/users-guide/dataphor-service.md`: 770/166, 163 operator failures, 104 cascade, 59 remaining, and the 59 partitioned as 34 corpus-side (12 broken text, 22 contradicted expectation) + 22 blocked pushdown (19 range, 3 collation) + 3 whose device defect is fixed and whose expectation is the corpus's as well (146, 148, 717). The paragraph still says in as many words that the fixture's families and the triage are two different partitions whose counts are not meant to reconcile, and now says how many failures the families cover (143 of 166) so the next reader does not have to re-derive it.
- **`LiveDeviceTest`'s cross-reference** was repointed: it sent a reader to this slug for the PostgreSQL grouping, and now names the two blocked tickets that hold the conclusions.

## What else was touched, and why

- **A migration-notes entry** on `docs/migration-notes/devices-and-connections/the-postgresql-device.md`, with its `pages.tsv` line. An application can notice this: a restriction or a join on `CompareText` over a device table that used to find nothing now finds rows. `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` both pass (310 entries, 0 errors; the page is well under its 4,000-word cap).
- **An arm appended to `tickets/fix/bug-mssql-device-operator-coverage-failures`**, which the ticket said already names this map: it now carries the shape that was adopted here, the index cost, and the measured fact that folding fixes equality and nothing else - so that stage does not re-derive any of it. The SQL Server map itself was **not** touched, as the ticket instructed.
- **Two stale counts corrected.** `AGENTS.md` said the device translation corpus is 26 cases and `docs/modernization-plan.md` said 36 goldens per device; both are 41 as measured today (40 before this ticket's case), and each now carries the command or the method rather than only the number.

## Known gaps - read these before passing it

- **The sign still disagrees with the engine for text that differs by more than case, and this change does not touch that.** Measured on 16.2, before and after, identically: `CompareText("A_B", "ab")` is **29** in the engine, which compares the underscore with `B` by character code, and **-1** on the device, whose collation puts the underscore before any letter. `CompareText("[x", "ax")` is 26 against -1 the same way. Folding fixes equality only; the ordering is the database's collation. That is `device-pushdown-comparison-and-order-semantics`' question, it is recorded at the code site, in the migration note and in that ticket's existing collation arm, and it is **not** a regression - it was equally true of `SQLCompare`.
- **One server, one collation.** Everything live here was measured on PostgreSQL 16.2 on a trust-authentication cluster whose `initdb` locale is `English_United States.1252`. `lower()` is standard SQL and the device behaves identically on 13 through 18 by an earlier measurement, but nothing here re-ran that matrix, and a database created with a different locale or an ICU provider could fold differently for non-ASCII text.
- **`lower()` rather than `upper()`.** .NET's `OrdinalIgnoreCase` folds *up*, so for text whose characters sit between `Z` and `a` the two choices give opposite signs. Since the ordering is the database's collation rather than ordinal either way, neither choice makes the device agree with the engine, and that is why this was not treated as the deciding factor - but a reviewer who thinks `upper()` is closer to the engine's intent has a defensible case, and the change would be one word in one string plus the two goldens.
- **The corpus's `NegativeTest` still cannot see a refusal raised when a row is read**, which is why 19 range checks report "failed to throw" against a device that does refuse the value the moment a row reaches the engine. Unchanged here; recorded in the fixture's remarks, in the blocked pushdown ticket and in the SQL Server ticket's harness arm.
- **`Max(String)` and `Min(String)` in the engine ignore case where every other D4 String comparison does not** (`AggregateNodes.cs`, the `NOTE:` at the site, 2009 upstream behaviour, recorded by corpus check 659). Untouched, and it is an arm of the pushdown ticket, because it means no collation choice lets a device reproduce D4's `Max(String)`.
- **No `IString` map was changed on this device because it has none** - `grep -n IString libraries/PGSQLDevice/Source/SystemCatalog.d4` returns nothing. The SQL Server device has the same wrong map twice, for `String` and `IString`; both are that ticket's.

## Tripwires parked

- **`NOTE:` at the map site in `libraries/PGSQLDevice/Source/SystemCatalog.d4`**: folding both sides costs the column's own index for a restriction or a join on this operator; nothing known indexes on `CompareText`, so the simple form is kept, and a deployment that needs the index can add an expression index over `lower()` of the column.

## Reproducing it

```bash
SCR=<scratchpad>
"/c/Program Files/PostgreSQL/16/bin/initdb.exe" -D "$SCR/pgdata" -U postgres --auth=trust -E UTF8
"/c/Program Files/PostgreSQL/16/bin/pg_ctl.exe" -D "$SCR/pgdata" -o "-p 15432 -c listen_addresses=127.0.0.1" -l "$SCR/pg.log" -W start
dotnet build Dataphor.slnx
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~PGSQLDeviceTranslationGoldenTests|FullyQualifiedName~MSSQLDeviceTranslationGoldenTests|Name=Globalization"
"/c/Program Files/PostgreSQL/16/bin/pg_ctl.exe" -D "$SCR/pgdata" -m fast stop
```

To read the SQL and the five rows by hand rather than through the fixture, the route is `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copy of `artifacts/layout/debug/Libraries` with its own `--instance-directory`: `System.RegisterLibrary('PGSQLDevice')` as a batch of its own, then `SetLibrary('PGSQLDevice')`, then `create device ... class "PostgreSQLDevice.PostgreSQLDevice"` with `"Server"`, `"Port"` and `"Database"`, then `CreateDeviceUser('Admin', '<device>', 'postgres', '')` - without the device user the start fails with *28000: role "Admin" does not exist*. A before-and-after is two copied library folders and two instance directories, with the pre-fix `AlphoraPGSQLDevice.dll` in one of them; `SystemCatalog.d4` is an embedded resource of that assembly, so the map travels with it. `D4ToSQL('<device>', '<query>')` gives the generated SQL without executing anything, and `Diagnostics.ShowPlan('<script>')` is what shows whether a restriction carrying a D4 variable is pushed to the device.

A run log is at `tickets/.logs/bug-pgsql-device-operator-coverage-failures.final.log`, with the pre-change roll-up beside it in `.before.log`.
