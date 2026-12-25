description: Updating or deleting a row in a SQL Server or PostgreSQL table did nothing, and reported no error, when one of the row's key columns had no value; reading a large value from such a row failed. All of these now work.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, tests/DAE.Server.Tests/DeviceNilKeyProbe.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
----
# A SQL device could not find a row again when its key had a nil in it

The SQL devices find a row again with `column = @P` for each column of the clustering key, and passed a null parameter where the row had no value. In SQL nothing equals null, so the statement found no row.

`SQLDevice.AddKeyColumnCondition` now adds each key column to the condition: `column = @P` with its parameter where the row has a value, `column is null` with no parameter where it has none. The update, the delete and the deferred read (`SQLTable.GetDeferredStatement`) all use it.

`ARowWhoseKeyHasANilIsFoundAgain`, in `LiveDeviceTest` and `LivePGSQLDeviceTest`, makes the 13 changes and reads of `DeviceNilKeyProbe` on the device and in memory and compares the rows. K81 in the known-defects record describes the defect.

## Review findings

**Found: SQL Server can now change more than one row too. The handoff, the migration note and the follow-up ticket named only PostgreSQL.** A SQL Server unique index with a `where` clause (`where b is not null`, the usual way to let one repeat a null) is adopted as an ordinary key. Measured on SQL Server 2016 LocalDB: with rows `(1, null, 2)` and `(1, null, 3)`, an update meant for one changed both. Before this ticket it changed neither. PostgreSQL does the same with such an index. It also does it with no null involved, over `unique (a) where v > 100`, and that was wrong before this ticket.

- Fixed here: the migration note's advice names both servers and both kinds of index.
- Not fixed here: the cause, which is what key such a table should be given. The measurements were added to `bug-a-unique-index-that-allows-repeated-nulls-is-adopted-as-a-key` in `plan/`, which already owned the PostgreSQL half and the same query. **It should land before a release.** Until it does, a change that used to be lost can reach rows it was not meant for.

**Found beside it, added to the same ticket:** the index query takes the columns an index only carries (`include (...)`) for key columns. `unique (a) include (c)` is adopted on SQL Server as `key { c, a }`. It was so before this ticket.

**Checked by reading, nothing found.**

- For a row whose key has every value, the new method builds the same expression, parameter names, values and order as each of the three loops it replaced, so the statement is unchanged. This closes the handoff's gap about the missing statement test; no test was added, because the translation goldens cannot reach these statements.
- `InternalVerifyUpdateStatement` and `InternalVerifyDeleteStatement` have no overrides, so nothing depends on the shape of the condition.
- The other place that searches by key, `SQLDeviceCursor`, already handled nulls.
- The deferred statement is built for each row, so one row's `is null` cannot be reused for another.
- Line endings and byte-order marks of the edited files are preserved.

**Tests.** The one probe shared by both servers was kept as it is: each line is a different change or key type, and none restates the implementation. None was added. The case counts in `AGENTS.md` (28 and 37) match the attributes.

**Documentation.** K81 is correct. No page under `docs/architecture/` describes how a device finds a row again, so none needed a change.

**Tripwires:** none. Nothing noticed was conditional.

**Left as they are.** A statement by key that changes no row still reports nothing; that is a separate question. Application transactions have their own fault with these rows, in `bug-an-application-transaction-leaves-out-rows-whose-key-has-a-nil`.

## What was run

`dotnet build Dataphor.slnx` (Debug): no errors. Then one set, wider than the implement stage's by the other SQL Server and PostgreSQL connection fixtures, the device definition fixtures and the scripts that change rows:

- SQL Server LocalDB: `LiveDeviceTest`, `MSSQLVersionMatrixTest`, `MSSQLSpatialColumnReadTest`, `MSSQLBinaryParameterTest`, `MSSQLTextParameterTest`, `MSSQLDiscardedTransactionTest`. 57 passed, 1 skipped.
- PostgreSQL 16: `LivePGSQLDeviceTest`, `PGSQLStatementSavepointTest`. 53 passed, 1 skipped. The skip in each is the corpus case, which reports its recorded failures as a warning.
- No database server: `DeviceTranslationGoldenTests`, `DeviceColumnTypeMappingTests`, `DeviceClassAttribute*`, `DeviceSupportedAlgorithmTest`, `DeviceShutdownTest`, `DeferredDeviceStopTest`, `DeviceRequiresAuthenticationTest`, `DeviceOperatorMapDefaultClassTest`, and the scripts `DML`, `Cursors`, `Devices`, `KeyAffectingUpdate` and `SerializationDevices`. 111 passed, 1 failed.
- The failure is `DML`, and it is not this ticket's. It fails every time with the error `bug-a-type-with-a-constraint-and-a-special-value-cannot-be-dropped`, in `fix/`, already records, and it uses no SQL device.
- `check_notes.py`, `check_size.py` and the documentation link check after the edits, and `check_paths.py` before them: no findings.
