description: The suite of 1,180 checks that proves a database device works writes each check's outcome into a table, and that table is emptied again the moment one check fails against the database server - so the report at the end lists only the checks that ran after the first failure, and everything before it disappears without a word.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/libraries/TestFramework.Coverage.Devices/Documents/TestPGSQLDevice.d4
difficulty: medium
repro: verified
----
## What happens

The device-coverage corpus is 1,180 recorded cases - one per D4 scalar type and per operator - run against a real device by the D4 operator `TestDevice(ADeviceName, AID)` in `tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4`. Each case's outcome is recorded as a row of `DeviceCaseResults`, a table of the same library held on a device, and the script that drives the run (`TestPGSQLDevice.d4`, and its SQL Server sibling) ends by reading that table and raising one error listing every case whose `Status` is `"Failed"`. That error text is the run's whole result: the live fixtures read it and nothing else.

The recording does not survive a transaction failure. The fixture runs the script as a single statement, so the engine opens one implicit transaction around it; each case's result row is written inside a D4 `try ... commit;` block, which is a *nested* level inside that transaction and so does not reach the database on its own. When a statement fails on the server the device raises its transaction-failure error, which sets the stop-error flag on the process, and the engine then rolls back **every** open transaction level - the outer implicit one included. Every result row written up to that point goes with it. From that point on there is no ambient transaction, so each later case's `try ... commit;` is an outermost transaction and does commit for real, which is why the cases *after* the first failure are the ones that appear.

So the summary is not "the cases that failed". It is "the cases that failed at or after the first server-side failure", and nothing says which part of the corpus was dropped.

## What was measured

Measured 2026-12-08 against PostgreSQL 16.2 (a cluster from the installed binaries on a spare port), `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~PGSQL"`:

- The summary names exactly eight cases, 786 to 793, and every one of them is the known `Time`-column failure. Nothing below 786 appears at all.
- The first of those eight carries the text *Transaction failure on device "...". All active transactions have been rolled back.* - the rollback that discards the earlier rows, visible in the run's own output.
- Case 70 is missing from the summary although it cannot pass: the keyless table of `Binary` it creates is refused by the engine with error 113221, *the device does not support comparison for the type "System.Binary" of key column*, which is raised in `SQLDevice`/`Schema` and so is the same on every SQL device and needs no server to see. `bug-a-keyless-table-of-pictures-cannot-be-created-in-a-device` records that refusal. Its result row was written before case 786 and discarded with the rest.

That is 785 of 1,180 cases - roughly two thirds - whose outcome the PostgreSQL run no longer reports, and the same would happen to any device whose server fails a statement part-way through.

## Why it matters now

This is the only automated check that the PostgreSQL device maps types and operators correctly, and it is the check the six open `bug-pgsql-device-*` tickets will be measured against. Continuous integration starts a PostgreSQL server and runs it on every push, so the loss is silent on every build. Two failure families that `LivePGSQLDeviceTest` used to pin - the ordering pair (cases 706 and 707, `device-pushdown-comparison-and-order-semantics`) and case 70 - had to be removed from that fixture's known-failure list when `bug-pgsql-connection-discards-the-error-code` landed, precisely because they stopped being reported; the fixture's remarks on `KnownFailureFamilies` record that and point here.

Nothing is wrong with the transaction behaviour that exposed this. A PostgreSQL transaction really is unusable after a failed statement and the engine really should roll it back; the corpus's assumption that a result row written inside the ambient transaction will still be there at the end is what no longer holds.

## What a correct outcome looks like

- A corpus run reports the outcome of every case it ran, whatever any individual case did to the transaction. A reader of the summary can tell "no other case failed" from "no other case was reported".
- It holds for both live device fixtures and for any future device, not only for PostgreSQL. SQL Server does not abort a transaction on an ordinary statement error, which is why this has never been visible there - so a fix that only tracks what PostgreSQL does would leave the next device to rediscover it.
- Whatever changes, the corpus's 1,180 expected values are untouched. They are the record of correct behaviour and there is no reference runtime to re-derive them from.
- `LivePGSQLDeviceTest.KnownFailureFamilies` can carry the families that genuinely fail again, with the case ids, and its remarks lose the paragraph explaining what is missing.

## Leads, not decisions

Three shapes were visible from the code; none was measured, and choosing between them is this ticket's work.

- **Run the corpus with no ambient transaction.** The fixture could clear implicit transactions on the process it runs the script on (`ServerProcess.UseImplicitTransactions`, reachable from D4 as `SetUseImplicitTransactions`), so that every case's `try ... commit;` is an outermost transaction from the first case rather than only after the first failure. The 395 cases from 786 onwards already run in exactly that mode in the current run and produced no spurious failure at all - no *current transaction is aborted* and no *an object named "..." is already defined* in the output - which is the evidence for this shape. What was not checked is the first 785 cases in that mode, and whether a case that fails after creating a table leaves it behind when there is no transaction to undo it.
- **Record each result outside the run's transaction.** A result row could be written on a process of its own, so the recording is independent of whatever the case under test did. This is a change to a pre-3.1 D4 library document, which `test-pre-3-1-scripts-policy` says is the owner's call, so it needs that ruling first if it is the chosen shape.
- **Have the fixture read the results rather than the raised error.** The fixture could query `DeviceCaseResults` itself after the run instead of reading the script's error text. It does not help by itself - the rows are gone either way - but it would let the fixture also check that it has a row per applicable case, which is the assertion that would have caught this.

A reproduction belongs with whichever shape is chosen: the lowest layer that shows it is a corpus run against a server whose first failure is part-way through, asserting that the summary accounts for every applicable case rather than only the tail.

## Second arm, added 2026-12-09 by bug-pgsql-device-time-is-timestamp: no operator case runs at all

The premise above - "1,180 recorded cases - one per D4 scalar type and per operator - run against a real device" - is wrong, and measuring it was how this was found. **No operator case is applicable to a SQL device, so none has ever run.** The corpus therefore checks that a value of each D4 scalar type survives a round trip through the device, and checks nothing about how the device translates an operator, on either SQL device.

Measured 2026-12-09 against PostgreSQL 16.2, by driving the corpus by hand through `dataphor d4 run --in-process` so that each case's result row committed (the loss this ticket's first arm describes otherwise hides the picture), then reading the tables with `psql`:

- `DeviceCase` holds **1,184** rows, of which **1,062** are enabled: 252 of `Type` = `Type`, 810 of `Type` = `Operator`.
- `ApplicableDeviceCases` after `PrepareApplicableDeviceCases('TestDevice')` holds **210** rows, and `select "Type", count(*) ... group by 1` on it returns one row: `Type | 210`. Not one `Operator` case.
- `DeviceCaseResults` then holds 210 rows, 3 of them `Failed` (cases 70, 1017 and 1018).

The site is the operator arm of `PrepareApplicableDeviceCases`, `tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4` lines 27-65. It joins `DeviceOperators` to `Operators { Name, OperatorName }`, then to `IdealDeviceOperators where IsSupported over { OperatorName }`, and then to `DeviceCase where Enabled = true`. The last join is natural, so it joins on `Name` - and the two `Name`s are different spellings of an operator:

- `Operators.Name` (and so `DeviceOperators.Operator_Name`) is the engine's generated name: `System.Time.ReadAsString0000000256`.
- `DeviceCase.Name` for an operator case is the corpus's own mangled spelling: `System.Time.ReadAsString_System_Time_`.

They never match, so the operator half of the union is always empty. The type half matches because `DeviceCase.Name` for a type case is the scalar type's name exactly (`System.Time`), which is what makes 210 cases appear and hides the hole. `IdealDeviceOperators` is not the problem: `System.Time.ReadAsString` and the other fourteen `Time` operators are all there with `IsSupported = 1`.

Why it belongs here rather than in a ticket of its own: it is the same document, it is measured the same way, and the third lead above - "check that it has a row per applicable case" - would be satisfied by 210 rows and still miss 810 cases, so a fix for the first arm that did not know about this one would close the ticket while the hole stayed open. A correct outcome for this arm is that an operator case applies to a device that maps its operator, and that a run says how many cases of each kind it ran. The 1,062 expected values stay untouched either way.

**Expect failures when the operator cases start running.** Two were measured by hand on 2026-12-09 and neither is new:

- `System.Time.ReadAsString` disagrees with its own stored expectation on *every* device, the in-memory one included. The corpus expects `"11:01:00"` for `Time(11,1,1)`, `"12:32:32"` and `"23:59:59"` - a twenty-four-hour form, and the first of the three does not even match its input - where the engine's own `TimeAsStringReadAccessorNode` renders `DateTime.ToString("T")`, giving `11:01:01 AM`, `12:32:32 PM` and `11:59:59 PM`. So the expectation, not the device, is what disagrees with the engine, and the project's rule forbids editing it: whoever lands this arm has to settle which is the specification and route that to `blocked/` if the answer is not in the reference documentation.
- The SQL Server device's `System.Time` string maps are wrong against the engine, verified on SQL Server 2016 LocalDB: `System.Time.ReadAsString` translates to `Convert(varchar, <datetime>)`, which returns `Jan  1 1900  2:30PM` for `Time(14,30,45)` where the engine returns `2:30:45 PM` - a date it should not carry, no seconds; and `System.ToString(System.Time)`, which is hand-built in `libraries/MSSQLDevice/Source/SystemCatalog.d4`, returns `0:00:45 AM` for `Time(0,0,45)` where the engine returns `12:00:45 AM`, because its hour arm tests `DatePart(hh, …) > 12` and so renders the midnight hour as `0`. The PostgreSQL side of both is correct as of `bug-pgsql-device-time-is-timestamp`; `tests/goldens/devices/MSSQL/Query.Extend.Time.sql` pins the first of the two SQL Server translations, so the golden is where a fix for it shows up. The review of that ticket filed the SQL Server half as `bug-mssql-device-time-renders-as-wrong-text` - it is a defect in a shipped device rather than a prediction about this corpus, and it carries a third arm the review found by reading: `System.ToString(System.DateTime)` has the same midnight-hour arm. So this ticket does not own that fix; what it still owes is that the operator cases run at all, which is what would have caught all three.
