description: The first time the recorded operator checks were run against a PostgreSQL database, 66 of them disagreed with what Dataphor itself answers - dates and amounts rendered as the wrong text, out-of-range values accepted instead of refused, comparisons answered by the database's own rules. This ticket sorts them into families and files the fixes.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/PGSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/PostgreSQLDevice.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs
difficulty: hard
repro: verified
----
## Why this exists

The device-coverage corpus of `tests/libraries/TestFramework.Coverage.Devices` holds 810 switched-on checks of kind `Operator` - one per D4 operator signature - and until 10 December 2026 not one of them had ever run against either SQL device, because the corpus's applicability query joined on the wrong spelling of an operator name. `debt-the-device-corpus-loses-the-results-before-its-first-failure` corrected that query and the two live device fixtures now drive the corpus one check per statement, so these checks run on every pass of `LivePGSQLDeviceTest` against a configured server.

With the corrected query, 726 of those checks apply to a PostgreSQL device, and they were run by hand on 2026-12-10 against PostgreSQL 16.2. **556 pass. 170 fail.** 104 of the 170 record *No transaction in progress for this process.* and are not verdicts at all - the server refused the statement as the check intended, the device's transaction-failure handling then rolled every transaction level away, and the corpus's own `commit` raised; that is an arm of `bug-a-nested-transaction-is-not-reflected-at-the-database`.

**The remaining 66 are real, and this ticket owns them.** They are the first operator coverage this device has ever had. Each is a D4 operator that the device maps - so it is translated into SQL and answered by PostgreSQL - where the answer disagrees with what the engine itself gives, or where the corpus's own text cannot compile.

This is a triage ticket, deliberately: it names families rather than one site, and its job is to split into one implement ticket per family with a reproduction each. That is the same shape `bug-mssql-device-live-coverage-failures` took for the SQL Server side, which split into `bug-a-memory-table-order-index-uses-a-random-key` and `bug-device-current-time-comes-from-the-database-clock`.

## The 66, by family

Check ids are `DeviceCase.ID` as the corpus holds it today; the `/n` after a name is the check's `Sequence`. The message is the first line of the recorded `Results`.

| # | Family | Checks | Example message |
|---|---|---|---|
| 29 | **An out-of-range value the database accepts where D4 refuses it.** Each is a check whose statement must be refused; the device pushes the cast or the arithmetic into PostgreSQL, which does not apply D4's range. | `ToByte(Integer)` 866-869, `ToByte(Long)` 875-878, `ToByte(Short)` 888-891, `ToByte(String)` 895-898, `ToInteger(Decimal)` 922-923, `ToInteger(Money)` 931-932, `iAddition(Byte,Byte)` 231, `iMultiplication(Byte,Byte)` 462, `iSubtraction(Byte,Byte)` 587, `Insert(String,Integer,String)` 509, `Remove(String,Integer,Integer)` 724-725, `SubString(String,Integer)` 770, `SubString(String,Integer,Integer)` 772-773 | *ToByte(Integer) failed to throw on numbers outside of the range of a Byte.* |
| 8 | **A date, time or amount rendered as the wrong text.** | `System.Date.ReadAsString` 120, `System.DateTime.ReadAsString` 146 and 148, `System.Money.ReadAsString` 709, `System.Time.ReadAsString` 798, `ToString(Date)` 990, `ToString(DateTime)` 991, `ToString(Money)` 996 | *System.DateTime.ReadAsString(DateTime) failed.* |
| 4 | **A comparison answered by the database's rules rather than D4's.** Related to the blocked ticket `device-pushdown-comparison-and-order-semantics`, which owns whether a comparison pushed into a server is promised to give the engine's answer; check whether each of these is that question or a plain translation defect. | `CompareText(String,String)` 101, `iGreater(Name,Name)` 388, `iInclusiveLess(String,String)` 423, `Max(String)` 659 | *System.iGreater(Name,Name) failed. Did not compare case sensitively.* |
| 3 | **Guid.** Two send a statement PostgreSQL has no function for; one fails inside the engine. | `NameFromGuid(Guid)` 717, `ToString(Guid)` 993, `System.Guid.ReadValue(Guid)` 227 | *42883: function lower(uuid) does not exist* and *Unable to cast object of type 'System.Guid' to type 'System.String'* |
| 4 | **Bit shifts.** | `iShiftRight(Byte,Integer)` 558, `iShiftRight(Integer,Integer)` 559, `iShiftRight(Long,Integer)` 560, `iShiftRight(Short,Integer)` 561 | *iShiftRight(Integer,Integer) failed.* |
| 3 | **Average.** | `Avg(Integer)` 57 and 58, `iAggregate(table)` 250 | *System.Avg(Integer) failed.* |
| 2 | **Outer joins.** | `iLeftJoin(table,table)` 431, `iRightJoin(table,table)` 552 | *Specified iLeftJoin(table,table) failed.* |
| 2 | **A D4 list literal reaching the server as text.** The statement's argument is a comma-separated list that arrives at PostgreSQL as a string literal. | `ToTime(String)` 1001, `ToVersionNumber(String)` 1003 | *22007: invalid input syntax for type time: "23,12,56"* |
| 3 | **One-off translations.** | `Ceiling(Decimal)` 100, `iMultiplication(Decimal,Decimal)` 463, `DayOfWeek(DateTime)` 170 | *Invalid numeric value* / *The input string '1e18' was not in a correct format.* / *System.DayOfWeek(DateTime) failed.* |
| 8 | **Not the device: the check's own text cannot compile or refers to something that is not there.** These belong with the pre-3.1 script policy rather than with a device fix - see below. | `System.Binary(String)` 71, `iEqual(Name,Name)` 366, `iEqual(UserID,UserID)` 371, `IsSpecial(Binary)` 568, `LastIndexOf(String,String)` 611, `LastPos(String,String)` 612, `ToGuid(String)` 918, `IsLetter(String)` 1182 | *Unterminated string constant.* / *Unable to resolve operator reference "GroupName" with signature "(System.String)".* / *Unknown identifier "ListBinaryBinaryBinaryTestTable".* |

## Two constraints on whoever works this

**Never edit an expected value.** The corpus's recorded expectations are the record of correct behaviour and there is no reference runtime to re-derive them from. That cuts both ways here, and one case is already known to go the other way: the corpus's expectation for `System.Time.ReadAsString` is a twenty-four-hour form (`"11:01:00"` for `Time(11,1,1)`, which does not even match its input) where the engine's own accessor renders `DateTime.ToString("T")`, giving `11:01:01 AM`. So for check 798 the *expectation* disagrees with the engine on every device, the in-memory one included, and which of the two is the specification is a question for the reference documentation - and for `blocked/` if the documentation does not settle it. Do not make it pass by editing either side without that answer. The same question may apply to the other rendering checks in family 2; check each against the engine before assuming the device is wrong.

**The eight checks in the last family are not device defects.** Their text cannot compile, or names an operator or table the engine does not have (`System.GroupName(String)`, `ListBinaryBinaryBinaryTestTable`). That is the same category as `test-pre-3-1-scripts-policy`'s "live intent, broken text", and the ruling on repairing such text is the owner's. Do not include them in a device fix; either add an arm to that policy ticket with the eight and their defects, or leave them as a known-failure family naming it.

## Reproducing any of this

By hand, with no NUnit fixture and in about two minutes of setup. A throwaway PostgreSQL cluster from the installed binaries, and the built command-line runner over a copy of the layout's `Libraries` folder:

```
initdb -D <scratch>/pgdata -U postgres --auth=trust -E UTF8
pg_ctl -D <scratch>/pgdata -o "-p 15432 -c listen_addresses=127.0.0.1" -l <scratch>/pg.log start
cp -r artifacts/layout/debug/Libraries <scratch>/Libraries
artifacts/layout/debug/bin/dataphor.exe d4 run --in-process --instance corpus --library-directory <scratch>/Libraries --instance-directory <scratch>/inst <script>
```

with `DATAPHOR_INSTANCE_DIRECTORY` set to the same instance directory. The setup script registers `Frontend`, `TestFramework`, `PGSQLDevice` and `TestFramework.Coverage.Base`, sets the current library to the last of those, creates `TestingDevice` and `TestDevice` as `class "PostgreSQLDevice.PostgreSQLDevice"` with `reconciliation { mode = { command }, master = device }` and attributes `"Server"`, `"Port"`, `"Database"` and `"ShouldDetermineVersion" = "True"`, gives each a device user (`CreateDeviceUser('Admin', '<device>', 'postgres', '')`), starts `TestingDevice`, registers `TestFramework.Coverage.Devices` and starts `TestDevice`.

Then (the corrected applicability query is in `Logic.d4` in the tree, so a copied `Libraries` folder built from the current layout already has it):

- `PrepareApplicableDeviceCases(ObjectName('TestDevice'));` as a statement of its own, so its rows are committed;
- a generated script with one `TestDevice(ObjectName('TestDevice'), <id>);` line per applicable id - one statement per check is what makes every result survive; a single statement loses them all at the first server-side failure;
- then read `DeviceCaseResults` with `psql` straight out of the device's database. That is the only way to see them from outside.

936 checks this way took 1 min 14 s. One check on its own is a second: `TestDevice(ObjectName('TestDevice'), 798);` and then read the one result row. `select "Table", "InsertTableStatement", "BeforeScript", "Script", "AfterScript" from "DeviceCase" where "ID" = <id>` gives the check's own text, which is what it asserts.

Check ids are generator-assigned and drift from the `/*<n>ID, */` comments in `InsertDeviceCase.d4`: read `DeviceCase` for `ID`, `Name` and `Sequence` rather than trusting a comment.

## What splitting this should produce

One implement ticket per family that is a device defect, each naming the translation it changes and carrying its own reproduction - the pattern `bug-pgsql-device-time-is-timestamp` used, which measured its fifteen corrected translations by hand against a live cluster. The rendering family needs the specification question settled first, or settled per check. The two families that are not device defects (the eight broken checks, and whichever of the comparison four turn out to be `device-pushdown-comparison-and-order-semantics`) go to the tickets that already own them rather than to new ones.

The SQL Server device has the same hole and has never run an operator check either; its corpus does not run at all today for an unrelated reason (`test-pre-3-1-scripts-policy`, third arm). Expect a sibling set there once it does, and note that at least two SQL Server rendering defects are already filed as `bug-mssql-device-time-renders-as-wrong-text`.

## TODO

- Confirm the 66 against a live cluster from the route above, and for each family decide whether it is a device translation, a corpus-text repair, or the pushdown-semantics question.
- For each rendering check in family 2, compare the corpus's expectation with what the engine's own accessor gives on the in-memory device, before assuming the device is at fault. Route to `blocked/` any whose specification the reference documentation does not settle.
- Split into one implement ticket per device-defect family, each with its reproduction and the translation it changes. Keep this slug on the last of them.
- Add the eight broken checks as an arm of `test-pre-3-1-scripts-policy`, or record them as a known-failure family naming it.

## Appended 11 December 2026: half of the second TODO is already answered for the date and time checks

From `bug-mssql-device-time-renders-as-wrong-text`, which owns the SQL Server device's rendering maps and measured this while reproducing them. The corpus's own `ToString` expectations over all three date and time types are the engine's rendering exactly: `System.ToString_System_Date_` expects `12/25/2004` and `1/1/1951`, `System.ToString_System_DateTime_` expects `1/2/2004 2:01:01 AM`, and `System.ToString_System_Time_` expects `12:21:32 PM`, `11:12:56 PM`, `1:56:21 AM` and `4:30:00 AM` (`InsertDeviceCase.d4` lines 1013, 1014 and 1021) - which is what `DateTime.ToString("d")`, `("G")` and `("T")` give in the culture the suite runs in, and those are the format strings both the engine's `ReadAsString` accessors and its `ToString` nodes use (`src/engine/DAE/Runtime.Instructions/NativeAccessorNodes.cs` and `DateTimeNodes.cs`). So for the date and time members of family 2 the corpus and the engine agree about what the text is, and the device is at fault: checks 990 and 991 (`ToString(Date)` and `ToString(DateTime)`) fail because this device renders ISO text - `({0})::date::varchar` and `({0})::varchar` - where the engine renders `3/4/2026` and `3/4/2026 12:00:45 AM`.

The three `ReadAsString` expectations are the ones that disagree, with the engine and with each other: the `Time` check expects a twenty-four-hour `11:01:00` for `Time(11,1,1)`, which does not match its own input, and the `DateTime` check has two sequences expecting `2/4/2004 11:01:01` and `2004-2-4 11:01:01` for the same operator, so they cannot both pass whatever any device does. The `Date` check (120) expects the engine's `2/4/2004`, so it is a device defect here too. Nothing about the `Money` members of the family was measured. That leaves a much smaller question for the documentation than the family's size suggests: three expectations, not eight.
