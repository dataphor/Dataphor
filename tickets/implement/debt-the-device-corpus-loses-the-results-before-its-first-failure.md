description: The suite of checks that proves a database device works throws most of its own results away and skips three quarters of the checks it holds, so the report at the end is neither complete nor the whole set. Run every check, keep every result, and say how many of each kind ran.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/libraries/TestFramework.Coverage.Devices/Documents/TestPGSQLDevice.d4, tests/DAE.Server.Tests/TestEnvironment.cs, AGENTS.md, docs/users-guide/dataphor-service.md
difficulty: hard
repro: verified
----
## What this is

`tests/libraries/TestFramework.Coverage.Devices` holds a corpus of recorded checks for a database device - one row of its `DeviceCase` table per check, with the table to create, the data to insert, the D4 statement to run and the expected answer written into the statement itself. The D4 operator `TestDevice(ADeviceName, AID)` in that library's `Logic.d4` decides which checks apply to the device in front of it, runs them, and writes each one's outcome as a row of `DeviceCaseResults`. Two NUnit fixtures drive it against a real server: `LivePGSQLDeviceTest` (PostgreSQL, gated on `DATAPHOR_TEST_PGSQL`) and `LiveDeviceTest` (SQL Server, gated on `DATAPHOR_TEST_MSSQL`).

Two things are wrong with the harness, and they have to be fixed together because each hides the other. Everything below was measured on 2026-12-09 and 2026-12-10 against PostgreSQL 16.2 on a throwaway `initdb` cluster on port 15432; the exact route is in *How this was measured* at the end.

## Arm one: the whole run is one transaction, and the first server-side failure empties it

The fixture runs the corpus as a single D4 statement, so the engine opens one implicit transaction around the lot. Each check's result row is written inside a D4 `try ... commit;` block, which is a *nested* level inside that transaction and so reaches the database only when the outer level commits.

On the PostgreSQL device every server error is a transaction failure - `PostgreSQLConnection.IsTransactionFailure` returns true for any `PostgresException`, because a PostgreSQL transaction really is unusable after a failed statement. The device wraps such an error as *Transaction failure on device "...". All active transactions have been rolled back.*, which sets the stop-error flag on the process, and `ServerProcess.EndTransactionalCall` then rolls back **every** open level, the outer one included.

So at the corpus's first server-side failure three things go at once:

- every result row written so far;
- the contents of `ApplicableDeviceCases`, the table `TestDevice` filled in at the start of the same statement and is reading from;
- the usability of the cursor that is walking that table - it either dries up without a word or raises *current transaction is aborted*.

**Measured.** With arm two below fixed so that the operator checks run, a single-statement run of 936 applicable checks recorded **8 results**, for checks 46 to 55, and then ended reporting success. 928 checks produced no record and nothing said so. Driving the identical set one check per statement recorded all 936.

There is a further reason a single statement cannot be made sound, not just undurable: after that rollback the rest of the statement runs with no ambient transaction at all, and a write to a device table with no transaction open is silently discarded (`bug-a-device-write-with-no-transaction-is-silently-discarded`). So a check that runs after the first failure may have had its test data thrown away and may be passing vacuously. Of the eight results above, seven say *Succeeded*; whether any of them really ran is unknown.

**The lead the fix ticket recorded for this arm does not work.** Switching implicit transactions off on the process (`SetUseImplicitTransactions(false)`) was measured and makes it worse, not better: with the flag off, `PrepareApplicableDeviceCases` reports success and writes nothing at all to the database. Minimal case - three statements, flag off, one `insert` of one row into a device table: the session then counts the row and PostgreSQL does not hold it. That is the separate defect named above. Do not take this lead.

### What to do instead: one check, one statement

Give each check its own statement, so each gets its own implicit transaction and its own commit. D4 cannot do this from inside `TestDevice`: everything within one operator invocation is one transactional call, and `Execute('...')` runs on the same process inside the same transaction. The statement boundary has to come from the caller, so the driving loop moves into C#, shared by both fixtures.

The shape, measured end to end:

- `PrepareApplicableDeviceCases(ObjectName('<device>'));` as a statement of its own - its own implicit transaction, so the rows are committed and no later rollback can take them.
- `delete DeviceCaseResults where DeviceName = ObjectName('<device>');` as a statement of its own.
- the applicable ids, read out of `ApplicableDeviceCases` with their `Type`;
- `TestDevice(ObjectName('<device>'), <id>);` once per id, each as its own statement;
- the results read back out of `DeviceCaseResults`, and the roll-up built from them.

**Measured:** 936 checks this way, all 936 results recorded, 1 min 14 s wall clock through the command-line runner (one process start, 938 statements). The per-check `create table`/`drop table` left nothing behind that upset a later check. For the 210 checks that apply today it should be well under half a minute.

Reading a set of rows out into C# needs no cursor plumbing: `Concat` already builds the roll-up string the script raises today, and the same trick gives the id list and the result list in one `Evaluate` each. Use a cursor instead if that reads better; this is a note, not a requirement.

### What the roll-up must say

The fixture's report today is the error text of the driving script, which is one line per failed check and nothing else - so "no other check failed" and "no other check was reported" look the same. The new roll-up must distinguish them:

- a header line with the counts: how many checks ran, broken down by `Type` and `Operator`, and how many succeeded and failed;
- one line per failure, as now;
- and an assertion, separate from the known-failure families, that `DeviceCaseResults` holds a row for **every** applicable check, naming the ones it does not. That assertion is the one that would have caught this whole ticket.

### Where the driving scripts end up

`TestPGSQLDevice.d4` and `TestMSSQLDevice.d4` stay where they are, for Dataphoria and for a run by hand, but they stop being what the fixtures execute. Say so in a comment at the top of each: the script reports only the checks after the first server-side failure, and that is why the fixtures drive the corpus themselves.

Adopting the shared driver in `LiveDeviceTest` has a side effect worth knowing before you start: that fixture currently never reaches the corpus at all, because `TestMSSQLDevice.d4`'s third statement cannot succeed on any version (`test-pre-3-1-scripts-policy`, third arm). A fixture that drives `TestDevice` itself never runs that statement, so the SQL Server corpus runs for the first time on this platform. That is a gain, but it will produce failures nobody has triaged. Bound it: record what it reports as known-failure families, and if there is more than a family or two with no ticket, point them at one new `fix/` triage ticket rather than triaging them here. The known-failure entry naming `test-pre-3-1-scripts-policy` has to change shape too - that script is no longer what the corpus case runs - and the policy ticket's third arm still wants its ruling for the script's own sake, so leave it alone.

## Arm two: no operator check has ever applied to a SQL device

The corpus holds 1,184 checks of which 1,062 are switched on: **252 of kind `Type` and 810 of kind `Operator`**. `PrepareApplicableDeviceCases` decides which apply. Measured: 210 apply, every one of them a `Type` check, and **not one of the 810 `Operator` checks**. So the corpus proves that a value of each D4 scalar type survives a round trip through the device, and proves nothing whatever about how the device translates an operator - on either SQL device.

The site is the operator arm of that operator, `Logic.d4` lines 27-65. Its last join is natural, so it joins `DeviceCase` on the column both sides call `Name` - and the two `Name`s are different spellings of an operator:

- the left side carries `Operators.Name`, the engine's generated catalog name, `System.Time.ReadAsString0000000256`;
- `DeviceCase.Name` for an operator check is the corpus's own mangled spelling, `System.Time.ReadAsString_System_Time_`.

They never match, so the operator half of the union is always empty. The type half matches because `DeviceCase.Name` for a type check is the scalar type's name exactly (`System.Time`), which is what makes 210 checks appear and hides the hole. `IdealDeviceOperators` is not at fault: its own `Name` column holds the *mangled* spelling and its `OperatorName` the plain one, and `System.Time.ReadAsString` is there with `IsSupported = 1`.

### The fix, measured

The mangled spelling is derivable from the catalog: it is `Operators.OperatorName` followed by `Operators.Signature` with `(`, `)`, `, ` and `.` each turned into `_`. `System.Time.ReadAsString` with signature `(System.Time)` gives `System.Time.ReadAsString_System_Time_`, which is exactly what the corpus holds. So join on that:

```
(
	(
		(
			(DeviceOperators where (Device_Name = ADeviceName) over { Operator_Name, Device_Name })
				join (Operators over { Name, OperatorName, Signature } rename { Name Operator_Name })
		)
			add { (OperatorName + Signature.Replace('(', '_').Replace(')', '_').Replace(', ', '_').Replace('.', '_')) MangledName }
	)
		{ MangledName, Device_Name } rename { MangledName Name }
)
	join (IdealDeviceOperators where IsSupported over { Name })
	join (DeviceCase where Enabled = true)
	over { ID, Device_Name, Type }
	rename { Device_Name DeviceName }
```

Measured with that in place, against PostgreSQL 16.2: **936 checks apply - 210 `Type` and 726 `Operator`**. The 59 switched-on operator check names it leaves out are exactly operators this device does not map (`MSSQLDevice.*` and `SQLDevice.SQLText` typed operators, the aggregates `System.All`/`System.Any`, `System.IndexOf`, `System.iPower`, `System.GroupName` and so on), which is the right answer: a check applies when the device maps that operator.

Two notes on the shape. `over { ... }` directly after an `add { ... }` reports *Target table type does not have a column named "Device_Name"*; the `{ ... } rename { ... }` form above works, which is why it is written that way. And projecting `IdealDeviceOperators` over its `Name` rather than its `OperatorName` is what keeps the join signature-exact: joining through `OperatorName` instead also works and yields 758 operator checks, 32 of them checks for an overload this device does not map, so it is the looser and wrong answer.

### Is editing `Logic.d4` allowed? Yes. Do not route this to `blocked/`

`Logic.d4` is a pre-3.1 document, and this project's rule is that an expected value in a D4 test script is never edited. **No expected value is being edited.** The 1,062 expected values live in `InsertDeviceCase.d4` and are untouched; what changes is the harness query that decides which of them to run, and that query has never matched anything on any version - an operator's catalog name has carried its object id since long before 3.1, which is the same fact `test-pre-3-1-scripts-policy`'s third arm already records. That puts this squarely in the "live intent, broken text" category the policy ticket proposes repairing under a ticket that shows the text could not have run; this ticket shows it. Repair it in place rather than adding a corrected copy beside it: the broken operator is the one Dataphoria's own device-coverage forms call.

## What a correct outcome looks like

- A corpus run reports the outcome of every check it ran, whatever any individual check did to the transaction, and a reader of the report can tell "no other check failed" from "no other check was reported".
- The report says how many checks ran, of each kind.
- Operator checks apply to a device that maps the operator, and 936 of them run against a PostgreSQL device.
- The mechanism is not PostgreSQL-specific: both live fixtures use it, and so would a fixture for a future device.
- The corpus's 1,062 expected values are untouched.
- `LivePGSQLDeviceTest.KnownFailureFamilies` carries the families that genuinely fail, with their check ids, and its remarks lose the paragraph explaining what is missing from the report.

## What will fail once the operator checks run

Measured on 2026-12-10 by driving all 936 checks one per statement against PostgreSQL 16.2: **173 failures - 3 `Type` and 170 `Operator`**. The 3 type failures are the two families the fixture already records (check 70, and 1017/1018). The 170 operator failures fall in two groups.

**104 of them are not verdicts at all.** Every one is a check whose `BeforeScript` calls `NegativeTest` - the corpus's own helper for "this statement must be refused" - and every one records *No transaction in progress for this process.* The server refuses the statement as the check intends, the device's transaction-failure wrapping rolls every level away, and the corpus's own enclosing `try ... commit;` then raises on its `commit`. So the check's real outcome is unknown. That is a defect in the engine's transaction handling rather than in the corpus or the device, and it is recorded as an arm of `bug-a-nested-transaction-is-not-reflected-at-the-database`, which proposes the fix (reflect a nested D4 transaction at the database as a savepoint). If that has landed by the time you get here, these 104 report their real verdict; if not, record them as one known-failure family naming that slug.

**66 are real, and they are the first operator coverage this device has ever had.** `bug-pgsql-device-operator-coverage-failures` carries the measured grouping, the check ids and the messages, and owns the ones that have no ticket yet. Point each known-failure family at whatever slug owns it when you land.

## Tests

The reproduction for arm one is the assertion described above - that the report accounts for every applicable check - so no separate test is owed for it; it is the fixture's own new assertion, and the way to show it works is to run the corpus against a server where a check fails part-way through, which PostgreSQL 16.2 does (check 70 fails before the operator checks begin). State in the handoff what the run reported, with the counts.

Arm two owes a characterization test for the applicability query itself, because it is the piece with real branching and no server can show it is right: a case that asserts the counts - 252 switched-on type checks and 810 operator checks in the corpus, and for a device, one applicable operator check per mapped operator the corpus has a check for. The lowest layer that shows it is a D4 script against the in-memory device under `TestFramework.Coverage.Devices`, or a case in the live fixture if the device's operator maps are what makes it meaningful; prefer the former. Do not assert the absolute figure 726 - it is a function of this device's operator maps and will move when the device maps more - assert the relationship.

## Which tests to run

Build first (`dotnet build Dataphor.slnx`). Then the two live device fixtures by name and nothing wider:

```
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest"
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest"
```

plus the new characterization test by name, and the coverage scripts for any engine area a bug met along the way touches. Name the filters in the handoff.

## How this was measured

A throwaway PostgreSQL cluster from the installed binaries, and the built command-line runner over a copy of the layout's `Libraries` folder - no NUnit fixture needed for any of it:

```
initdb -D <scratch>/pgdata -U postgres --auth=trust -E UTF8
pg_ctl -D <scratch>/pgdata -o "-p 15432 -c listen_addresses=127.0.0.1" -l <scratch>/pg.log start
cp -r artifacts/layout/debug/Libraries <scratch>/Libraries
artifacts/layout/debug/bin/dataphor.exe d4 run --in-process --instance corpus --library-directory <scratch>/Libraries --instance-directory <scratch>/inst <script>
```

with `DATAPHOR_INSTANCE_DIRECTORY` pointing at the same instance directory. The setup script registers `Frontend`, `TestFramework`, `PGSQLDevice` and `TestFramework.Coverage.Base`, sets the current library to the last of those, creates `TestingDevice` and `TestDevice` as `class "PostgreSQLDevice.PostgreSQLDevice"` with `reconciliation { mode = { command }, master = device }` and attributes `"Server"`, `"Port"`, `"Database"`, `"ShouldDetermineVersion" = "True"`, gives each a device user (`CreateDeviceUser('Admin', '<device>', 'postgres', '')` - without it the start fails with *role "Admin" does not exist*), starts `TestingDevice`, registers `TestFramework.Coverage.Devices` and starts `TestDevice`. The counts and the per-check results were then read with `psql` straight out of the device's database, which is the only way to see them: the driving script ends in a `raise`, which rolls its own work back. To patch the applicability query without touching the tree, edit `Logic.d4` in the *copied* `Libraries` folder and use a fresh instance directory and a fresh database.

The 936-per-statement run was a generated script with one `TestDevice(ObjectName('TestDevice'), <id>);` line per applicable id, after `PrepareApplicableDeviceCases` had been run in a statement of its own so its rows were committed.

## TODO

### Phase 1 - the applicability query

- Replace the operator arm of `PrepareApplicableDeviceCases` in `tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4` with the derived-name join above. Preserve the file's tabs and CRLF endings and its lack of a byte-order mark.
- Confirm against a live PostgreSQL device that 936 checks apply, 210 `Type` and 726 `Operator`, and that the 59 unmatched operator check names are operators the device does not map.
- Add the characterization test for the applicability counts and relationship described under *Tests*.

### Phase 2 - the shared per-check driver

- Add a driver shared by both live fixtures (a type of its own in `tests/DAE.Server.Tests`, or a member of `TestEnvironment` if that reads better) that prepares the applicable checks in a statement of its own, clears this device's results, runs one statement per check, reads the results back, and returns the roll-up with its counts header.
- Assert that there is a result row for every applicable check, naming any that are missing, separately from the known-failure families.
- Point `LivePGSQLDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer` at the driver instead of `ExecuteScript('...', 'TestPGSQLDevice')`.
- Point `LiveDeviceTest.TheDeviceCoverageCorpusRunsAgainstTheServer` at the driver too, and reshape its known-failure entry: it no longer runs `TestMSSQLDevice.d4`, so the entry naming `test-pre-3-1-scripts-policy` is no longer what that case is about. Record what the SQL Server corpus reports, as families.
- Add a comment at the top of `TestPGSQLDevice.d4` and `TestMSSQLDevice.d4` saying what they can and cannot report and that the fixtures no longer run them.

### Phase 3 - the families and the record

- Record every remaining failure family in each fixture's known-failure list with the ticket that owns it. The 104 `No transaction in progress` checks go to `bug-a-nested-transaction-is-not-reflected-at-the-database` as one family if that has not landed; the real operator failures to `bug-pgsql-device-operator-coverage-failures` or whatever has replaced it.
- Remove the paragraph in `LivePGSQLDeviceTest`'s remarks that explains what is missing from the report, and the sentence in `LiveDeviceTest`'s remarks that says the PostgreSQL sibling had to measure case 70 for it.
- Update `AGENTS.md` (the `LivePGSQLDeviceTest` bullet, which states the 210-of-1,180 figures and names this ticket) and `docs/users-guide/dataphor-service.md` (both the SQL Server and the PostgreSQL measurement paragraphs state the old counts).
- Say in the handoff what the two runs reported, with the counts header, and what the wall clock was for each.
- No migration note: nothing here is in an application, a deployment script or a public type. No architecture page either, unless the driver turns out to want one - the corpus is described in `AGENTS.md`.
