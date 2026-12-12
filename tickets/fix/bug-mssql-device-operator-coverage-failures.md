description: The first time the recorded checks for a SQL Server database were all run, 254 of the 962 failed - but most of those are one problem repeating: a test table the checks share is left behind in the database, so every later check that needs that table cannot create it. This ticket sorts the failures into families and files the fixes, starting with the leftover tables, because until those are cleared most of the failures say nothing at all.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4, tests/libraries/TestFramework.Coverage.Base/Documents/CreateTableFunctions.d4, libraries/SQLDevice/Source/SQLDevice.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4
difficulty: hard
repro: verified
----
## Why this exists

The device-coverage corpus of `tests/libraries/TestFramework.Coverage.Devices` holds 1,184 recorded checks of which 1,062 are switched on. Until `debt-the-device-corpus-loses-the-results-before-its-first-failure` landed, **none of them had ever run against a SQL Server**: `LiveDeviceTest` ran the library's `TestMSSQLDevice.d4`, whose third statement cannot succeed on any version, so the run stopped before the corpus began. That ticket replaced the script with a C# driver that runs each check as its own statement, and also corrected the applicability query, which had matched no operator check on either SQL device.

Measured 2026-12-10 against SQL Server 2016 LocalDB (`MSSQLLocalDB`), on a database the fixture empties at the start of the run, in 1 m 33 s to 2 m: **962 checks apply - 210 of kind `Type` and 752 of kind `Operator` - 708 pass and 254 fail (5 `Type`, 249 `Operator`).** The failures and their check ids are in `LiveDeviceTest.KnownFailureFamilies`, which carries the same measurement and the ticket that owns each family.

This is a triage ticket, deliberately: it names families rather than one site, and its job is to split into one implement ticket per family with a reproduction each. That is the shape `bug-pgsql-device-operator-coverage-failures` takes for the PostgreSQL side of the same corpus, and the shape `bug-mssql-device-live-coverage-failures` took before it.

## Arm one, and it gates everything else: twenty test tables are left behind on the server

**172 of the 254 failures are one cascade.** The corpus's checks share a set of test tables, created and dropped by each check that needs one (`CreateTableFunctions.d4` in `TestFramework.Coverage.Base` holds the create and drop operators, and `CheckDeviceItemFromTable` in the corpus's `Logic.d4` calls them). Twenty of those tables end up present on the SQL Server and absent from the D4 catalog, and from then on:

- the first check to create such a table fails with SQL Server's own message, *There is already an object named 'TripleIntegerTestTable' in the database* - 20 failures, one per table;
- every later check that creates the same table fails with the engine's, *An object named "TestFramework.Coverage.Devices.TripleIntegerTestTable" is already defined* - 152 failures.

A further **29 checks record only *Unable to open cursor.*** with no cause under it, which may be more of the same. So of the 254 failures, **as many as 201 report no verdict on anything**: their real outcome is unknown until this is fixed. The largest victims are `ListStringTestTable` (32 checks), `TripleIntegerTestTable` (24) and `ListLongTestTable` (22).

**Why it appears only now.** Each check is its own statement and so commits, which is what makes every check's result survive. Under one statement for the whole corpus - what the old script did - the run's final rollback took every leftover table with it, so nothing was left to collide with. The PostgreSQL device shows no cascade at all under the same driver: every server error there is a transaction failure, so the check's own `create table` is rolled back along with the check.

**The shape of the defect.** In the pair of messages above, the server has the table and the catalog does not. That is a rollback that undid the catalog's table variable and not the server's table: a device data-definition command the engine's rollback does not take back. Start there - `SQLDeviceSession`'s transaction handling in `libraries/SQLDevice/Source/SQLDevice.cs` and how a device's DDL participates in it - and read `bug-a-nested-transaction-is-not-reflected-at-the-database` first, which records that a SQL device opens a database transaction only at the outermost level. The alternative possibility, that the corpus's own `finally` fails to drop the table after a failed check, is cheap to rule out: the recorded error of the check *before* the first collision says whether its cleanup raised.

Whether the answer turns out to be in the device, in the engine's rollback or in the corpus's own cleanup, it is one root cause and it has to be settled before any of the other families can be read as a verdict.

## The other families

Check ids are `DeviceCase.ID` as the corpus holds it today; they are generator-assigned and drift from the `/*<n>ID, */` comments in `InsertDeviceCase.d4`, so read `DeviceCase` for `ID`, `Name` and `Sequence` rather than trusting a comment. The message is the first line of the recorded `Results`.

| # | Family | Checks | Example message |
|---|---|---|---|
| 10 | **An out-of-range value the server accepts where D4 refuses it.** Each is a check whose statement must be refused; the device pushes the cast or the arithmetic into SQL Server, which does not apply D4's range. The PostgreSQL sibling has 29 of these. | `ToInteger(Decimal)` 922-923, `ToInteger(Money)` 931-932, `SubString(String,Integer)` 770, `SubString(String,Integer,Integer)` 772-773, `Remove(String,Integer,Integer)` 724-725, `Insert(String,Integer,String)` 509 | *ToInteger(Decimal) failed to throw on Decimals unrepresentable as numbers.* |
| 7 | **Not the device: the check's own text cannot compile or names something that is not there.** The same category as `test-pre-3-1-scripts-policy`'s "live intent, broken text"; the PostgreSQL sibling has the same set. Not this ticket's. | `iEqual(Name,Name)` 366, `iEqual(UserID,UserID)` 371 (both name `System.GroupName(String)`, which the engine does not have), `LastIndexOf(String,String)` 611, `LastPos(String,String)` 612, `ToGuid(String)` 918, `System.Binary(String)` 71, `IsLetter(String)` 1182 | *Unable to resolve operator reference "GroupName" with signature "(System.String)".* / *Unterminated string constant.* |
| 5 | **A comparison answered by the column's collation rather than by D4.** Belongs with `device-pushdown-comparison-and-order-semantics`, the blocked ticket that owns whether a comparison pushed into a server is promised to give the engine's answer. Not this ticket's. | `System.String/108` 761 and `/109` 762, `iEqual(String,String)` 368, `iGreater(String,String)` 391, `iGreater(Name,Name)` 388 | *System.String compared insensitively.* / *iEqual(String,String) failed. Did not compare case sensitively.* |
| 5 | **Padding and length.** This device's own; the PostgreSQL sibling fails none of them. | `PadLeft(String,Integer)` 718, `PadLeft(String,Integer,String)` 719, `PadRight(String,Integer)` 720, `PadRight(String,Integer,String)` 721, `Length(String)` 614 | *System.PadLeft(String,Integer) failed.* |
| 5 | **One-off translations.** | `Ceiling(Decimal)` 100, `DayOfWeek(DateTime)` 170, `IsSpecial(Binary)` 568, `iSubtraction(DateTime,DateTime)` 590, `ToMoney(Decimal)` 955 | *Invalid numeric value.* / *The datediff function resulted in an overflow.* / *Target row type does not have a column named "Boolean3".* |
| 3 | **A date or time read as text, where the corpus's expectation is what disagrees with the engine.** This family is now this ticket's: `bug-mssql-device-time-renders-as-wrong-text` corrected the device's five wrong rendering maps, measured on 10 December 2026 against SQL Server 2016 LocalDB, and `System.Date.ReadAsString` 120 passes as a result - it expected the engine's `2/4/2004` and that is what the device now returns. The three that remain fail on their own recorded expectations rather than on the translation, as the paragraph below sets out: the device now renders character for character what the engine renders. What is owed here is a ruling on what those three expectations ought to be, not a change to the maps. | `System.DateTime.ReadAsString` 146 and 148, `System.Time.ReadAsString` 798 | *System.DateTime.ReadAsString(DateTime) failed.* |
| 4 | **`EndsWith` and `StartsWith` disagree with the engine.** Also this device's own. Note that 752's message is the case-sensitivity complaint of the comparison family above, so whoever takes this should decide which of the two it belongs to. | `EndsWith(String,String)` 198-199, `StartsWith(String,String)` 751-752 | *EndsWith(String,String) failed. Not Working Regardless of String Case.* |
| 3 | **Bit shifts.** The PostgreSQL sibling fails the same operator with four overloads. | `iShiftRight(Byte,Integer)` 558, `iShiftRight(Long,Integer)` 560, `iShiftRight(Short,Integer)` 561 | *iShiftRight(Byte,Integer) failed.* |
| 2 | **An order answered by the server's rules rather than by D4's.** The ordering arm of the same blocked ticket; SQL Server orders a `uniqueidentifier` differently. Not this ticket's. | `System.Guid/300` 224 and `/301` 225 | *Next() returned an unexpected row.* |
| 2 | **Outer joins.** The same pair the PostgreSQL device fails. | `iLeftJoin(table,table)` 431, `iRightJoin(table,table)` 552 | *Specified iLeftJoin(table,table) failed.* |
| 2 | **A D4 list literal reaching the server as text.** The statement's argument is a comma-separated list that arrives at SQL Server as a string literal; the PostgreSQL sibling has the same pair. | `ToTime(String)` 1001, `ToVersionNumber(String)` 1003 | *Conversion failed when converting the varchar value '1,2,14' to data type int.* |
| 2 | **Two checks that record only a null reference.** No message beyond this, which is a defect wherever it is. | `ToByte(String)/5` 893 and `/6` 894 | *Object reference not set to an instance of an object.* |
| 1 | **Guid read as a value.** | `System.Guid.ReadValue(Guid)` 227 | *Unable to cast object of type 'System.Guid' to type 'System.String'.* |
| 1 | **The keyless table of `Binary`.** Already an arm of `feat-let-a-sql-device-key-a-binary-column`, and measured in the PostgreSQL sibling first. Not this ticket's. | `System.Binary/200` 70 | *Violation of insert transition for constraint "Key" defined on table "...ListBinaryTestTable"* |

Of the 53, **12 are already owned elsewhere** (the four rendering checks, the five comparison checks, the two ordering checks and the keyless table) and **7 are the corpus's own broken text**, which leaves about 34 for this ticket to split - once arm one has been fixed and the corpus re-measured, because up to 201 more checks have no verdict yet.

## Two constraints on whoever works this

**Never edit an expected value.** The corpus's recorded expectations are the record of correct behaviour and there is no reference runtime to re-derive them from. That cuts both ways, and the PostgreSQL sibling records one case already known to go the other way: the corpus's expectation for `System.Time.ReadAsString` is a twenty-four-hour form that disagrees with the engine on every device, the in-memory one included. Where the expectation and the engine disagree, which of the two is the specification is a question for the reference documentation, and for `blocked/` if the documentation does not settle it.

**The checks whose own text is broken are not device defects.** Either add an arm to `test-pre-3-1-scripts-policy` naming them with their defects, or leave them as the known-failure family that already names it. Do not make them pass by editing either side.

## Reproducing any of this

The fixture is the whole route, and needs no scratch cluster:

```
sqllocaldb start MSSQLLocalDB
dotnet build Dataphor.slnx
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest" --logger "console;verbosity=normal"
```

The corpus case reports its roll-up as a warning, so it shows as Skipped and its text is in the console output and the TRX: a counts header, then one line per failed check carrying the check's id, kind, name and sequence, and its recorded message. `DeviceCoverageCorpus` (`tests/DAE.Server.Tests`) is what drives it; a single check can be run on its own from a D4 session whose current library is the corpus library with `TestDevice(ObjectName('TestDevice'), <id>);`, after `PrepareApplicableDeviceCases(ObjectName('TestDevice'));`, and `select * from DeviceCase where ID = <id>` gives the check's own text, which is what it asserts.

## What splitting this should produce

One implement ticket for arm one, first and on its own, with a reproduction that shows the leftover table rather than the cascade. Then a re-measurement of the corpus with arm one fixed, because up to 201 of the 254 failures should change or disappear, and the families above are only worth splitting against what is left. Then one implement ticket per remaining device-defect family, each naming the translation it changes. Keep this slug on the last of them. The families that are not device defects go to the tickets that already own them rather than to new ones.

**What the rendering checks actually say, measured 10 December 2026** (appended from `bug-mssql-device-time-renders-as-wrong-text`, which owns the maps). The corpus's own `ToString` expectations over all three date and time types are the engine's rendering exactly: `System.ToString_System_Date_` expects `12/25/2004` and `1/1/1951`, `System.ToString_System_DateTime_` expects `1/2/2004 2:01:01 AM`, and `System.ToString_System_Time_` expects `12:21:32 PM`, `11:12:56 PM`, `1:56:21 AM` and `4:30:00 AM` (`InsertDeviceCase.d4` lines 1013, 1014 and 1021) - which is what `DateTime.ToString("d")`, `("G")` and `("T")` give in the culture the suite runs in. So for these types the corpus and the engine agree about what the text is, and it is only the three `ReadAsString` expectations that disagree - with the engine, and with each other. The `Time` check expects a twenty-four-hour `11:01:00` for `Time(11,1,1)`, which does not match its own input; the `DateTime` check has two sequences expecting `2/4/2004 11:01:01` and `2004-2-4 11:01:01` for the same operator, so they cannot both pass whatever any device does; and the `Date` check (120) expected the engine's `2/4/2004` and passes now that the device's maps are corrected. None of that lifts the rule above - an expected value still does not get edited without the documentation's answer - but it narrows the question to three expectations and gives that answer something concrete to be checked against.

## Appended 11 December 2026: what the PostgreSQL triage found, and one map that is identical here

The PostgreSQL sibling (`bug-pgsql-device-operator-coverage-failures`) finished its triage on 2026-12-11, re-measuring all 66 of its real failures against **what the engine answers for the same expression** rather than against the corpus's recorded expectation alone. Two results that this ticket's own split should expect to repeat, because the corpus is shared:

**Most of the failures were not device defects.** Of 66, ten were a wrong translation, 22 were the pushdown question (`tickets/blocked/device-pushdown-comparison-and-order-semantics`), and **34 were the corpus's own side**: 22 where the device returned exactly what the engine returns and the recorded expectation disagreed with both, and 12 whose own text cannot compile or names a table or operator that is not there. Those 34 now have a home - `tickets/blocked/device-corpus-expectations-the-engine-contradicts`, which carries the measured table and asks the owner for one ruling - and every one of them is a row of `InsertDeviceCase.d4` shared with this device, so the SQL Server run will fail the same 34 once its operator checks run. Read them off that ticket rather than re-measuring: `Avg(Integer)` returning a `Decimal` where the check expects an `Integer`, `DayOfWeek` being 0-based where the check expects 1-based, `ToInteger(Decimal)` rounding where the check expects a refusal, `255 >> 3` being 31 where the check expects 32, the `SubString`/`Insert`/`Remove` boundary checks, `ToString(Money)`, `Time.ReadAsString`, the two outer-join checks, and the twelve broken-text ones (71, 100, 366, 371, 463, 568, 611, 612, 918, 1001, 1003, 1182). Splitting this ticket should put them straight there instead of filing SQL Server duplicates.

**`System.CompareText(System.String, System.String)` is mapped to `SQLDevice.SQLCompare` in this device's script too** - `libraries/MSSQLDevice/Source/SystemCatalog.d4` line 608, and again for `IString` at line 720. D4's `CompareText` is ordinal *ignoring case* (`tests/libraries/TestFramework.Coverage.Scripts/Documents/Globalization.d4` states the rule and pins it on the engine), and `SQLCompare` is the plain comparison the database answers with its collation. On PostgreSQL that was measured as a defect - the device answered that `"Alphora"` and `"ALPHORA"` differ, where the engine answers they are the same text - and `bug-pgsql-device-operator-coverage-failures` corrects that device's map only. Nothing is measured here: this server's default collation is case-insensitive, so the same wrong map may well answer check 101 correctly on a casual test and still be wrong for a case-sensitive deployment, which is exactly the shape the blocked pushdown ticket warns about. Measure it against a real SQL Server as part of this ticket's split, in both collations if that is cheap, before deciding whether the map changes here.

**One fact about the harness that changes how a "failed to throw" result reads.** The corpus's `NegativeTest` runs `Execute('<statement>')`, and a bare table expression statement is compiled and never iterated - measured on the PostgreSQL side: `Execute('T add { ToByte(I) B };')` raises nothing where `Execute('var LX := T add { ToByte(I) B };')` raises. So a check of that shape can only ever see an error raised at compile time or by the server when the statement is opened, never one the engine raises as a row is read. Any "failed to throw" family in the SQL Server roll-up has to be read with that in mind before it is called a device defect.

## Appended 11 December 2026: `ToString(Money)` is a SQL Server device defect, not a corpus-side one

The paragraph above predicts that the 34 corpus-side findings of the PostgreSQL triage will repeat here, because the corpus rows are shared, and lists `ToString(Money)` among them. Measured on this machine while `bug-pgsql-device-renders-dates-and-amounts-as-wrong-text` landed, that one does **not** repeat: on SQL Server the device and the engine disagree, so check 996 is a device defect here where it is a corpus-expectation question on PostgreSQL.

What was measured, 2026-12-11. Both of this device's Money rendering maps emit the same SQL - `Convert(varchar, <column>)` - as `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` now records in its `RM` and `TM` columns (the two Money columns were added to that case by the PostgreSQL ticket). Against SQL Server LocalDB:

```
sqlcmd -S "(localdb)\MSSQLLocalDB" -E -Q "select convert(varchar, cast(98.60 as money)), convert(varchar, cast(-1.00 as money)), convert(varchar, cast(1000.50 as money)), convert(varchar, cast(0.128 as money));"
98.60    -1.00    1000.50    0.13
```

The engine's two rules are at the accessor and the conversion node: `Money.ReadAsString` is `decimal.ToString("F")` (`MoneyAsStringReadAccessorNode` in `src/engine/DAE/Runtime.Instructions/NativeAccessorNodes.cs`) and `ToString(Money)` is `decimal.ToString("C")`. So:

| map | the device returns | the engine returns |
|---|---|---|
| `System.Money.ReadAsString(Money)` | `98.60`, `-1.00`, `1000.50`, `0.13` | the same - **correct, do not change it** |
| `System.ToString(System.Money)` | `98.60`, `-1.00`, `1000.50`, `0.13` | `$98.60`, `($1.00)`, `$1,000.50`, `$0.13` |

Both go through one site each in `libraries/MSSQLDevice/Source/SystemCatalog.d4`: `ReadAsString` is a `Storage.TranslationString` of `"Convert(varchar, {{0}})"` and `ToString` is `class "MSSQLDevice.MSSQLToString"`. So the arm is the `ToString` one alone, and splitting the pair is the whole of it - the PostgreSQL device now renders `F` at the accessor and `C` at the conversion, and its `SystemCatalog.d4` carries the note saying why the two differ on purpose.

Two things the arm owes beyond the map:

- **A currency rendering in T-SQL has to be decided rather than assumed.** `C` in the process culture is `$`, a thousands separator and a parenthesised negative. `Convert(varchar, money, 1)` gives `98.60` with grouping but no symbol and a plain minus; `FORMAT(<value>, 'C', 'en-US')` gives the engine's text exactly but arrived in SQL Server 2012, and these maps are registered outside this script's version branches - the same constraint the comment above `System.ToString(System.DateTime)` already records for the date maps. So this is either a hand-built expression, as the date maps are, or a decision that the floor has risen. Whichever: say which in the entry, and do not change `ReadAsString`.
- **`LiveDeviceTest.EveryRenderingMapReturnsTheTextTheEngineReturns` has no Money half,** which is why nothing caught this. The PostgreSQL sibling of that case now covers all eight maps - four column types by two operators, reading each expectation from the engine at run time - and the SQL Server one covers six. Adding the `Money` column and the `Amount` row values to the SQL Server case is the reproduction for this arm, at the lowest layer that shows it.

Check 996's own recorded expectation (`0.01`, `-1.00`) happens to match what this device returns, so the check may well *pass* against a SQL Server while the device is wrong - the corpus is not the oracle for this one. Read the engine, not the check.
