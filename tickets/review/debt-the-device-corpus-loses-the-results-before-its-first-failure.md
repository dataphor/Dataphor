description: The suite of checks that proves a database device works now runs every check it holds, keeps every result, and says how many of each kind ran. It had been throwing most of its results away and skipping three quarters of the checks; both are fixed, and the checks that were skipped turn out to fail in numbers that need their own tickets.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/libraries/TestFramework.Coverage.Devices/Documents/TestPGSQLDevice.d4, tests/libraries/TestFramework.Coverage.Devices/Documents/TestMSSQLDevice.d4, AGENTS.md, docs/users-guide/dataphor-service.md, tickets/fix/bug-mssql-device-operator-coverage-failures.md
difficulty: hard
----
## What landed

Two arms, fixed together because each hid the other.

**Arm two - the applicability query.** The operator arm of `PrepareApplicableDeviceCases` in `tests/libraries/TestFramework.Coverage.Devices/Documents/Logic.d4` joined the corpus's own spelling of an operator against `Operators.Name`, the engine's generated catalog name, which carries the operator's object id (`System.Time.ReadAsString0000000256`). It never matched, so no operator check had ever applied to any device. It derives the corpus's spelling from the catalog now - `Operators.OperatorName` followed by `Operators.Signature` with `(`, `)`, `, ` and `.` each turned into `_` - and joins `IdealDeviceOperators` on its `Name` (the mangled spelling) rather than its `OperatorName`, which keeps the join signature-exact. The query is the only change inside the library; no expected value was touched.

**Arm one - the driving loop moved into C#.** `tests/DAE.Server.Tests/DeviceCoverageCorpus.cs` is new: it prepares the applicable checks in a statement of its own, clears that device's old results in another, runs **one `TestDevice(ObjectName('<device>'), <id>)` statement per check**, reads every result row back, and returns a roll-up with a counts header, one line per failed check (id, kind, name/sequence and message), and a block naming any applicable check that recorded nothing and any statement that raised past the corpus's own error handling. Both live fixtures call it. `TestPGSQLDevice.d4` and `TestMSSQLDevice.d4` stay in the library for Dataphoria and for a run by hand, each with a comment at the top saying what it can and cannot report.

**The new assertions, which are the reproduction for arm one.** Each corpus case now asserts, before the known-failure families, that every applicable check recorded a result, and that checks of both kinds (`Type` and `Operator`) apply. The second is what caught arm two and would catch it again.

### Measured, 2026-12-10

| | PostgreSQL 16.2 (throwaway cluster, port 15432) | SQL Server 2016 LocalDB |
|---|---|---|
| Applicable | **936** - 210 `Type`, 726 `Operator` | **962** - 210 `Type`, 752 `Operator` |
| Recorded a result | 936 | 962 |
| Passed / failed | 763 / **173** (3 `Type`, 170 `Operator`) | 708 / **254** (5 `Type`, 249 `Operator`) |
| Corpus case wall clock | 1 m 13 s | 1 m 33 s |
| Whole fixture | 1 m 38 s, 10 passed + 1 skipped of 11 | 1 m 52 s, 2 passed + 1 skipped of 3 |

The corpus itself holds 1,184 checks of which 1,062 are switched on: 252 `Type` and 810 `Operator`. Both numbers reproduce exactly on a second run of each fixture.

**PostgreSQL, where the 173 failures sit.** 104 of the 170 operator failures record *No transaction in progress for this process* - a check whose statement the server rightly refuses, after which the engine loses every transaction level and the corpus's own `commit` raises, so the check's real outcome is unknown (`bug-a-nested-transaction-is-not-reflected-at-the-database`). 2 are checks whose own text names `System.GroupName(String)`, which the engine does not have (`test-pre-3-1-scripts-policy`). 66 are real and are already filed as `bug-pgsql-device-operator-coverage-failures`, whose figures this run confirms. The 3 type failures are the two families the fixture already recorded (check 70, and 1017/1018).

**SQL Server, where the corpus has never run before.** 172 of the 254 failures are one cascade: twenty of the corpus's shared test tables end up present on the server and absent from the D4 catalog, so the first check needing such a table fails with SQL Server's own *There is already an object named 'X' in the database* and every later one with the engine's *An object named "..." is already defined*. A further 29 record only *Unable to open cursor*. So **as many as 201 of the 254 report no verdict on anything**, and the 53 that do are mostly siblings of the PostgreSQL families. Filed as `tickets/fix/bug-mssql-device-operator-coverage-failures.md`, a triage ticket whose first and gating arm is the cascade, with the whole grouping and every check id.

### Also updated

- `AGENTS.md`: both live-fixture bullets carry the new figures and case counts (11 and 3, both of which were stale at 2 and 1), and the skip list says which cases are Skipped and why.
- `docs/users-guide/dataphor-service.md`: the SQL Server measurement paragraph, a new *What the device-coverage checks now say* section for SQL Server, and the two PostgreSQL paragraphs that stated 210-of-1,180 and "none at all of the 810 operator cases".
- `tickets/fix/bug-pgsql-device-operator-coverage-failures.md` and `tickets/fix/bug-mssql-device-time-renders-as-wrong-text.md`: each carried a sentence this change makes false (that no operator check runs, and that the corrected query lives in a ticket rather than in the tree). Corrected in place, nothing else touched.

No migration note and no architecture page: nothing here is in an application, a deployment script or a public product type, and the corpus is described in `AGENTS.md`.

## Tests

| Test | What it verifies |
|---|---|
| `LivePGSQLDeviceTest.AnOperatorCaseAppliesWhereTheDeviceMapsThatOverload` (new) | The corpus holds 1,184 checks, 252 switched-on `Type` and 810 switched-on `Operator`; and the set of operator checks the applicability query decided apply is **exactly** the set of switched-on operator checks naming an overload this device maps that `IdealDeviceOperators` marks supported. Computed independently in C# from `DeviceOperators`, `Operators`, `IdealDeviceOperators` and `DeviceCase`, and compared both ways, so the old query fails it (0 applicable against 726 expected) and so does the looser join through `IdealDeviceOperators.OperatorName` (758 applicable, 32 of them overloads the device does not map). No absolute number for the applicable set - it moves when the device maps one more operator. |
| the two corpus cases' new assertions (changed) | That every applicable check recorded a result, and that both kinds of check apply. This is arm one's reproduction and arm two's guard; no separate test is owed for either. |

Nothing else is owed. The driver is wiring plus a report, both exercised by the two corpus cases on every configured run.

## What a reviewer should look at first

**The honest gaps, in the order they matter.**

1. **The characterization test is gated on `DATAPHOR_TEST_PGSQL`, so CI does not run it.** The ticket asked for a D4 script against an in-memory device, which would run everywhere; that is not possible and the reason is measured. Registering `TestFramework.Coverage.Devices` runs `DataTypesMSSQL.d4`, which alters the library's own default device to add three storage-length type maps, and a memory device answers *Unable to determine a default scalar type map for scalar type "TestFramework.D4Expression"*. So the corpus's tables need a SQL device - and a database server - before any of it can be read. If a reviewer sees a way to pin the applicability rule without the corpus's tables, that would be a real improvement; a `debt-` ticket is the right shape for it rather than reworking this.
2. **Arm one's "before" did not reproduce at the magnitude the ticket recorded, and the handoff should not pretend otherwise.** The ticket measured a single-statement run recording 8 results of 936. Measured here on 2026-12-10 with the corrected query and the old script path (`ExecuteScript('TestFramework.Coverage.Devices', 'TestPGSQLDevice')` as one statement): **934 of the 936 results survived - checks 44 and 45 were lost - and the script then died with an escaped runtime error from check 1182 rather than reaching its own roll-up.** Both defects of that path are real and are what the per-check driver removes (the new run records 936 and reports), but the loss is evidently timing- or state-dependent rather than a fixed 928, so do not quote the ticket's figure. The 173/104/66 breakdown the ticket predicted did reproduce exactly.
3. **The known-failure families assert that each recorded pattern still appears, and not that every failure falls in a family.** With 37 distinct messages on PostgreSQL alone, several collation- or version-dependent, a count or a full attribution pinned to one cluster would fail on the next server the support matrix is measured against. A new failure therefore reaches the TRX in the warning text rather than failing the run. That is a deliberate trade and it is stated in both fixtures' remarks; a reviewer who wants it tighter should say what would survive a different collation.
4. **`DeviceCoverageCorpus.RunEachCheck` rolls back a leftover transaction after a statement raises, and that path never ran.** No statement raised in either device's 1,898-statement run. It is eight lines inside the catch, and a reviewer who would rather have no unexercised code than a safety net should cut it - either call is defensible.
5. **The 29 SQL Server checks that record only *Unable to open cursor* are not diagnosed.** They may be more of the cascade or something else; the new fix ticket says so rather than guessing.
6. **Not measured:** the corpus against any PostgreSQL other than 16.2 (the ordering family at checks 706/707 is collation- or version-dependent and passes here), and against any SQL Server other than 2016 LocalDB.

**Worth reading with suspicion.** The new D4 in `Logic.d4` - its parenthesis structure took two attempts, and the first one parsed as far as `into` before failing. It is covered by `ParserRoundTripCorpusTest`, which parses every `.d4` in the repository and now re-emits this one. The `{ MangledName, Device_Name } rename { ... }` form is there because `over { ... }` directly after an `add { ... }` reports *Target table type does not have a column named "Device_Name"*; there is a comment at the site saying so.

## Which tests to run

Build first (`dotnet build Dataphor.slnx`). The implement stage ran, and these are the ring to widen from:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ParserRoundTripCorpusTest"
DATAPHOR_TEST_PGSQL='Host=127.0.0.1;Port=15432;Username=postgres;Password=' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LivePGSQLDeviceTest" --logger "console;verbosity=normal"
DATAPHOR_TEST_MSSQL='Data Source=(localdb)\MSSQLLocalDB;Integrated Security=SSPI' dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LiveDeviceTest" --logger "console;verbosity=normal"
python tools/docs-link-check/check_links.py
python tools/docs-size-check/check_size.py
python tools/docs-migration-notes/check_notes.py
```

All six were run and all pass (the parser corpus: 700 passed, 19 skipped, including the three changed `.d4` files; the doc checkers: 0 errors each). No full-suite or part run was made and none is owed by the diff: nothing outside the two live fixtures, the new driver and the corpus library's own harness query changed, and no coverage script reads any of them. A reviewer widening one ring would add the other device fixtures - `MSSQLVersionMatrixTest`, `PGSQLStore*`, `MSSQLStoreContractTests`, `DeviceTranslationGoldenTests` and both of its subclasses - though none of them touches the corpus library.

**Getting the two servers.** PostgreSQL needs no Docker: `"C:\Program Files\PostgreSQL\16\bin\initdb.exe" -D <scratch>/pgdata -U postgres --auth=trust -E UTF8` then `pg_ctl -D <scratch>/pgdata -o "-p 15432 -c listen_addresses=127.0.0.1" -l <scratch>/pg.log start` (about 10 s; `pg_ctl start` does not return to an agent shell, so start it and check `psql` separately, and stop the cluster before handing off). SQL Server is `sqllocaldb start MSSQLLocalDB`. Both fixtures create and empty their own databases.

## Validation by hand, if a reviewer wants to see the mechanism

The corpus can be driven without NUnit, which is how arm one was measured; `tickets/fix/bug-pgsql-device-operator-coverage-failures.md` has the full route. The short version, over a copy of the layout's `Libraries` folder and a scratch instance directory:

- `PrepareApplicableDeviceCases(ObjectName('TestDevice'));` as a statement of its own, then read `ApplicableDeviceCases` - 936 rows against a PostgreSQL device, 210 `Type` and 726 `Operator`;
- one `TestDevice(ObjectName('TestDevice'), <id>);` per id, each its own statement, then read `DeviceCaseResults` with `psql` out of the device's own database (the only way to see them from outside);
- for the contrast, `ExecuteScript('TestFramework.Coverage.Devices', 'TestPGSQLDevice');` as one statement, and read the same table: fewer rows, and the script dies before its roll-up.

The 84 switched-on operator checks that do *not* apply to a PostgreSQL device are the right answer and worth spot-checking: 59 distinct names are operators the device maps nothing for (`MSSQLDevice.*` and `SQLDevice.SQLText` overloads, `System.All`/`System.Any`, `System.IndexOf`, `System.iPower`, `System.GroupName`), and the other 10 are operators the device does map but which `IdealDeviceOperators` either marks unsupported (3) or has no row for at all (7, among them `System.iExtend`, `System.iJoin`, `System.Max(VersionNumber)`). That second group is the corpus's own judgement and is filtered by the same `where IsSupported` clause the query has always had.
