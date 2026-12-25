description: The tests that run Dataphor against real SQL Server and PostgreSQL databases include old recorded answers that disagree with Dataphor itself, and checks that cannot run because of typing mistakes in them. The owner has ruled that Dataphor's own answer wins, so repair the mistakes, keep the old answers on record as known differences, and say so in the tests and the documentation.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/DeviceGuidMapProbe.cs, tests/DAE.Server.Tests/DeviceMapComparison.cs, libraries/MSSQLDevice/Source/Device.MSSQL/MSSQLOperators.cs, libraries/MSSQLDevice/Source/SystemCatalog.d4, libraries/PGSQLDevice/Source/SystemCatalog.d4, AGENTS.md, docs/users-guide/dataphor-service.md, docs/modernization-plan/known-defects.md
difficulty: medium
----
Decided by the owner, recorded 2026-12-24 (none of the listed options; the owner's own words): *"Go primarily with what the implementation does, then with what seems most reasonable and least likely to break an existing application."*

The rule is already written into the plan by this ticket's plan stage: `docs/modernization-plan.md`, WS3, the bullet *Where a device-coverage check and the engine disagree, the engine's answer is the specification*. This ticket carries it out. **No engine or device behaviour changes, and no recorded expected value is edited.**

The owner's note also pointed at an application's source for questions about what existing applications do. The file that was to give its location, `tickets/.logs/target-application.txt`, did not exist when this was planned, so nothing below rests on that application. The one place it might have mattered is part 3, which therefore takes the choice that changes nothing.

## Terms

The *device-coverage corpus* is the table of checks in `tests/libraries/TestFramework.Coverage.Devices/Documents/InsertDeviceCase.d4`: one row per check, each holding D4 text to run and the answer it must give. `LiveDeviceTest` (SQL Server) and `LivePGSQLDeviceTest` (PostgreSQL) run it through `DeviceCoverageCorpus`. Each fixture has a `KnownFailureFamilies` list of regular expressions that the run's report must match, each naming the ticket that owns the failure.

**Find a row by its `Name` and `Sequence`, never by the number in its comment.** The ids a run reports are assigned as the rows are loaded, and from somewhere before check 366 they run one ahead of the `/*nnnID, */` comments, later two ahead.

## Part 1: repair the text of thirteen checks

Each edit below was tried on 2026-12-24 in a copy of the file and run against SQL Server 2016 LocalDB and PostgreSQL 16.2; the last two columns are what was measured. Every "from" text occurs exactly once in its row.

| Check | Row (`Name`, `Sequence`) | From | To | SQL Server | PostgreSQL |
|---|---|---|---|---|---|
| 71 | `System.Binary_System_String_`, 1 | `ListBinaryBinaryBinaryTestTable`; `'&ListTable({"Binary", "String", "Binary"});' Table`; `'' DropStatement` | `ListBinaryStringBinaryTestTable`; `'create table ListBinaryStringBinaryTestTable { Binary1 : Binary, String2 : String static tags { Storage.Length = "50" }, Binary3 : Binary };' Table`; `'drop table ListBinaryStringBinaryTestTable;' DropStatement` | fails, new reason | fails, new reason |
| 100 | `System.Ceiling_System_Decimal_`, 1 | `3.14d, 4. }` | `3.14d, 4d }` | passes | passes |
| 366 | `System.iEqual_System_Name_System_Name_`, 1 | `GroupName("CASETEST"), GroupName("CASETEST")` | `Name("CASETEST"), Name("CASETEST")` | passes | passes |
| 371 | `System.iEqual_System_UserID_System_UserID_`, 1 | `GroupName("CASETEST"), GroupName("CASETEST")` | `UserID("CASETEST"), UserID("CASETEST")` | fails on its answer | fails on its answer |
| 568 | `System.IsSpecial_System_Binary_`, 1 | `false Boolean3 }`; the third `row { ... }`, an exact copy of the second | `false Boolean2 }`; removed | fails, new reason | fails, new reason |
| 611 | `System.LastIndexOf_System_String_System_String_`, 1 | `"Integer})`; `2 integer3`; `<> ListStringStringIntegerTable` | `"Integer"})`; `2 Integer3`; `<> ListStringStringIntegerTestTable` | passes | passes |
| 612 | `System.LastPos_System_String_System_String_`, 1 | the same three as 611 | the same three as 611 | fails on its answer | fails on its answer |
| 893 | `System.ToByte_System_String_`, 5 | `'drop table ListStringTestTable;' DropStatement` | `'' DropStatement` | still loses its transaction (part 2) | passes |
| 918 | `System.ToGuid_System_String_`, 2 | `'NegativeTest('` | `'NegativeTest("'` | fails on its answer | fails on its answer |
| 955 | `System.ToMoney_System_Decimal_`, 1 | `-$2147483,648.00` | `-$2147483648.00` | fails on its answer | does not apply |
| 1001 | `System.ToTime_System_String_`, 1 | `"23,12,56"` | `"23:12:56"` | passes | passes |
| 1003 | `System.ToVersionNumber_System_String_`, 1 | `"1,2,3"` and `"1,2,14"` | `"1.2.3"` and `"1.2.14"` | passes | passes |
| 1182 | `System.IsLetter_System_String_`, 1 | `ListStringIntegerBooleanTestTable` | `ListStringBooleanTestTable` | passes | passes |

Why each still-failing one fails, so that nobody reads it as a bad repair:

- **371** expects `UserID("CASETEST") = UserID("CASETEST")` to be false. The two are the same text.
- **612** expects `LastPos(" Carbon", "East Carbon")` to be 5. It is 4, which is what check 611 records for the same search the other way round.
- **918** expects `ToGuid` to refuse two valid Guids.
- **955** expects `ToMoney(-32.768)` to be `-$32.77`. The engine does not round: `DecimalToMoneyNode` returns the decimal it was given.
- **71 and 568** store rows that differ only in a `Binary` column, which no SQL device can put in a key, so the second row is refused as a duplicate (*The table List...TestTable already has a row with ...*). That is `tickets/backlog/feat-let-a-sql-device-key-a-binary-column`, whose body already names both checks.

The table lengthening in 71 uses the form the file's own `ToGuid` rows use: `ListTable` makes a 20-character `String` column and the value is 32 characters, which is how it failed when only the table name was repaired.

## Part 2: record the rest as settled

After part 1 the measured totals are:

| | Applies | Passes | Fails | Settled by this ruling | `device-pushdown-comparison-and-order-semantics` | `feat-let-a-sql-device-key-a-binary-column` |
|---|---|---|---|---|---|---|
| SQL Server 2016 LocalDB | 962 | 905 | 57 (was 63) | 44 | 10 | 3 (70, 71, 568) |
| PostgreSQL 16.2 | 936 | 879 | 57 (was 64) | 30 | 24 | 3 (70, 71, 568) |

The totals come from the run with 71 repaired by table name only and 568 by column name only; a second run confirmed that the fuller repairs still leave those two failing. Measure again and write down what you see.

Settled, on both devices (27): 146, 148, 170, 371, 431, 509, 552, 558-561, 612, 717, 724, 725, 770, 772, 773, 798, 918, 922, 923, 931, 932, 988, 992, 996. On PostgreSQL only (3): 57, 58, 250 - `Avg(Integer)`, whose expected value is an `Integer` where the engine declares a `Decimal`. On SQL Server only (17): 945, 946, 949, 950 (`ToLong`), 955, and the twelve below.

**The twelve that lose their transaction** (893, 894, 915, 916, 936, 937, 953, 954, 959, 960, 978, 979) ask SQL Server to convert text that is not a number. It refuses, as the check wants, and discards the whole transaction, which holds the check's own table. They stay as they are. Changing `CheckDeviceItemFromTable` in `Logic.d4` would change what all 962 checks measure in order to pass twelve whose real answer is already right.

What to change in the fixtures:

- A settled family must stop naming this ticket, which will be gone from the board. Name the rule instead: one constant in `DeviceCoverageCorpus` holding `docs/modernization-plan.md#ws3-test-suite`. The tuple's first element is then an owner, either a ticket or that rule, so rename it (`Ticket` to `Owner`) and adjust the failure message in `AssertTheRecordedFailureFamilies`.
- The settled families of the two fixtures are now nearly the same list. Put the shared ones once in `DeviceCoverageCorpus`, each with a one-line reason, and leave each fixture its own: the lost-transaction family and 955 on SQL Server, `Avg` on PostgreSQL. This also gives the PostgreSQL fixture patterns for settled failures it has never named (57, 58, 170, 250, 371, 431, 552, 558-561, 612, 918).
- New messages to match: `iEqual(UserID,UserID) failed`, `LastPos(String, String) failed`, `failed to throw on non-Guid values`, `ToMoney(Decimal) failed`, `System.Avg(Integer) failed`, and `already has a row with` for 71 and 568, which belongs to the binary-column ticket.
- Delete the patterns that match nothing now: `GroupName`, the unknown identifier, `Invalid numeric value`, `Boolean3`, the unterminated string, `"," or ")" expected`, `Row expression cannot be converted`, and the comma-separated time and version pair. A leftover pattern fails the run.
- Check 371's message ends *Did not compare case sensitively*, which the SQL Server pushdown family's pattern also matches. Narrow that pattern so that 371 alone cannot keep it satisfied.
- Rewrite the remarks on both `KnownFailureFamilies` lists around the result: the totals, who owns what, and that no failure is an unowned device defect. They are long because they argued for this ruling; most of that argument can go.

## Part 3: an empty search text keeps the answer each device gives

What each side answers for a search for `""`, measured earlier except where noted:

| | Engine | SQL Server device | PostgreSQL device |
|---|---|---|---|
| `Pos`, `IndexOf` over `String` | -1 | 0, also over a nil value | -1 (the engine evaluates it; the device has no map) |
| `Pos`, `IndexOf` over `SQLDevice.SQLText` | -1 | 0, nil over a nil value | 0, nil over a nil value (from its `position()` translation, read rather than run) |
| `LastPos`, `LastIndexOf` over `String` | -1 | -1 | the value's length |

**Nothing changes.** Each of these is the answer the 3.x translation gave (compared with the source at `418a5d45`), and an application can depend on it without knowing: a filter written `Pos(ASearch, Name) >= 0` shows every row while `ASearch` is empty, and with the engine's -1 it would show none. For the same reason `MSSQLPos` and `MSSQLIndexOf` keep answering 0 over a nil value, where the earlier reviews proposed a guard: with the guard, rows whose column is nil would drop out of that unfiltered list. Check 722 records the 0 and keeps passing on SQL Server.

- At `MSSQLPos`, replace the two `NOTE:` paragraphs with one accepted-tradeoff `NOTE:` covering both the 0 and the nil case: what was declined, why, and *revisit if an application needs the engine's answer from a device*. Shorten the matching comment above `SQLDevice.Pos` in the SQL Server `SystemCatalog.d4` and point it there.
- Put a one-line accepted-tradeoff `NOTE:` above `System.LastIndexOf` in the PostgreSQL `SystemCatalog.d4`.
- The two `CharacterCountExpressions` methods and the `TextSearchRows` remarks leave the empty pattern out "because it would decide the ruling". Keep leaving it out and change the reason: the devices are allowed to differ from the engine here.

## Part 4: the other places that say a ruling is awaited

`grep -rn "device-corpus-expectations-the-engine-contradicts" libraries src tests docs AGENTS.md` lists them. Beyond the files above: the `NameFromGuid` comment in the SQL Server `SystemCatalog.d4`, the remarks in `DeviceGuidMapProbe.cs` and `DeviceMapComparison.cs`, the rendering-case remarks in both fixtures, and row K54 of `docs/modernization-plan/known-defects.md`. Ticket names used as history ("measured by ...") may stay.

The totals are also written in `AGENTS.md` (the `LiveDeviceTest` and `LivePGSQLDeviceTest` bullets) and in `docs/users-guide/dataphor-service.md` (*What the device-coverage checks now say*, and the PostgreSQL section's *None of the 61 operator-check failures* and the paragraph before it). Update the numbers and replace "needs a ruling" with the ruling, in plain words for an operator. Add one or two sentences to the user's guide, beside its paragraph on how a device compares text, saying that searching for an empty text answers differently on a device, with the table's facts.

No migration note is owed: nothing an application sees changes.

## Edge cases & interactions

- **File format.** `InsertDeviceCase.d4` is UTF-8 with no byte-order mark, CRLF, with very long lines. Edit it by a script that replaces bytes and asserts each "from" text occurs once in its row, then check that the diff is thirteen lines. `MSSQLOperators.cs`, the fixtures and the two `SystemCatalog.d4` files each keep the byte-order mark and line endings they have.
- **No expected value moves.** In review, read the thirteen-line diff for this: every edit is to a table or column name, a quote, an input value or a cleanup statement. The two that touch a number, 100 (`4.` to `4d`) and 955 (the comma), write the same number in a form that parses.
- **`SystemCatalog.d4` is an embedded resource** the device runs at startup, and `{{ }}` in it is significant. Only comments change; the translation goldens must not move.
- **The runs read the runtime layout**, not the source folder, so build before running. A run with `--no-build` after editing the `.d4` file tests the old copy.
- **A server is needed for the proof.** LocalDB is installed here (`sqllocaldb start MSSQLLocalDB`). PostgreSQL 16's own `initdb` and `pg_ctl` start a throwaway cluster on a spare port. CI's servers are different versions, so the totals stay unasserted, as now.
- **`device-pushdown-comparison-and-order-semantics` is still open** and edits the same two fixtures and the same user's guide section. Leave its families and its wording to it.
- **Failure families are matched against the whole report**, not check by check, so after changing the patterns compare the report's ids with the two lists above by hand.

## TODO

- Apply the thirteen repairs by script and check the diff.
- Move the settled families to the shared list, add and delete patterns, rename the tuple element, rewrite the remarks.
- Replace the empty-search comments with the accepted-tradeoff notes.
- Update the remaining comments, `AGENTS.md`, the user's guide and K54.
- `dotnet build Dataphor.slnx`, then run with both variables set: `LiveDeviceTest`, `LivePGSQLDeviceTest`, `MSSQLDeviceTranslationGoldenTests`, `PGSQLDeviceTranslationGoldenTests`, and the `InsertDeviceCase` case of `ParserRoundTripCorpusTest`. The two live fixtures use different servers and can run at the same time.
- Run `python tools/docs-size-check/check_size.py` and the link check from `.github/workflows/docs.yml`.
- In the handoff, list the thirteen repairs, the measured totals and the filters used.
