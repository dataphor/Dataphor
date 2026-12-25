description: While a form was editing data, rows of a SQL Server or PostgreSQL table whose key has a column with no value were missing, so they could not be seen, changed or deleted there, and nothing said so. They are there now.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/TableNodes.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, tests/DAE.Server.Tests/DeviceNilKeyProbe.cs, tests/DAE.Server.Tests/ApplicationTransactionTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections/the-key-an-adopted-table-gets.md, docs/reference/compiler-defines.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
difficulty: medium
----
# An application transaction has the rows whose key has a nil in it

An application transaction is the private copy of the data that a form edits before it is accepted. The engine fills it by looking each row it reads up again by its key, with `column = value`. Nothing equals a nil, so a row with a nil in its key was not copied.

## What changed

`Compiler.BuildFindByKey` (new, internal) builds a lookup by key that depends on the row being looked for:

- a row with a nil in its key is found by `BuildRowEqualExpression`, in which a nil matches a nil;
- every other row keeps the plain `BuildKeyEqualExpression`, and a key with no nilable column gets only that one, so its statement is unchanged.

Three lookups use it: the statement that copies a row in (`BaseTableVarNode.EnsureJoinATNode`), and `HasRowNode` and `HasDeletedRowNode` in `ApplicationTransaction.cs`, which keep a changed or deleted row from being copied in again.

## Where this differs from the implement ticket

**The longer condition is not used for every row.** The ticket asked for that and said its cost could not be measured. It can, with a larger source table. The engine cannot seek by the longer condition, so it reads the whole source table for each row copied. Seconds for ten application transactions that each read 90 rows, Debug build, six runs at a time, clock resolution one second:

| Source table | Before | Longer condition for every row | As built |
|---|---|---|---|
| in memory, 1,000 rows, `key { S }`, one nil | 0 | 5 | 0 |
| in memory, 1,000 rows, `key { A, B }`, `B` nil in half | 0 | 6 | 3 |
| SQL Server, 50,000 rows, `key { S }` | 1 | 3 | 1 |
| SQL Server, 50,000 rows, `key { A, B }` | 2 | 2 | 1 |
| PostgreSQL, 50,000 rows, either key | 2 | 1 to 2 | 1 to 2 |

**In-memory tables had the defect too**, where every column of the key is nil: `SeekTable.InternalOpen` gives up when no key column has a value. With a value in another column the seek finds the row, which is why the ticket saw in-memory tables work.

**`HasRowNode` and `HasDeletedRowNode` did need the change.** With only the copying statement corrected, a deleted row whose whole key is nil came back at the next read, on both servers and in memory.

## Known gaps

- An in-memory table with a nil in *part* of its key is now slower than before (the 0 to 3 s line above), because those rows are scanned for where the seek used to find them. A `NOTE:` at `BuildFindByKey` says what to do if it matters.
- A unique index that lets rows repeat a null is adopted as a key, so two such rows are one row to the transaction. That is `bug-a-unique-index-that-allows-repeated-nulls-is-adopted-as-a-key`, in `plan/`; it was not tested here.
- The dead `#if !USENAMEDROWVARIABLES` branches in `CompileTableMapRetrieveNodes` named variables that do not exist and could not compile. They went with the code they sat in, and so did that file's `#define`, which nothing else there used; `compiler-defines.md` now counts 9 files.

## Tests

| Test | What it verifies |
|---|---|
| `AnApplicationTransactionHasTheRowsWhoseKeyHasANil` in `LiveDeviceTest` and `LivePGSQLDeviceTest` | the changes of `DeviceNilKeyProbe`, made on the device inside an application transaction, leave the rows the engine has, both when read inside the transaction and after the commit |
| `ApplicationTransactionTest.TestRowWhoseWholeKeyIsNil` | with no database: a row whose whole key is nil is there, keeps its update, and stays deleted at the next read |

The probe's list gained one change, a delete by a key of one text column, which is the line that catches a deleted row coming back. It now runs each change on one process, so that a transaction can be joined.

Without the correction all 14 changes are wrong on both servers and the database-free test fails.

## What the implement stage ran

`dotnet build Dataphor.slnx` (Debug): no errors. Then, against SQL Server 2016 LocalDB and PostgreSQL 16.2, all passing except where noted:

- `FullyQualifiedName~LiveDeviceTest&Name~KeyHasANil` and `FullyQualifiedName~LivePGSQLDeviceTest&Name~KeyHasANil`: 2 each
- `FullyQualifiedName~ApplicationTransactionTest|FullyQualifiedName~StoredObjectNamesTest|FullyQualifiedName~RemoteEventHandlerCacheTest|Name=ApplicationTransactions`: 20
- `Name=RemoteATOperatorEvaluation|Name=Exceptions`: the first passed; the second is a recorded known failure (`test-pre-3-1-scripts-policy`) and failed in its recorded way

The rest of the two live fixtures was not run. `check_notes.py`, `check_size.py`, `check_paths.py` and the documentation link check: no findings. K82 in the known-defects record describes the defect.

## Review findings

No defect was found in the change. Two comments were added; no behaviour, test or document changed in review.

**Checked and correct**

- *Lookups.* The key, operand columns and nilable flags are the ones the old code used, and a key with no nilable column still compiles to the old condition. The statement's `if` tests only the row being copied, so the device still gets a plain `column = value` for an ordinary row.
- *Cases the tests do not cover*, run by hand on in-memory tables, all right: inserting a second row with an existing nil key inside a transaction is refused (whole key nil, and part of it); deleting a nil-key row, inserting it again and updating it, read inside the transaction and after the commit; a nil-key row inserted in a transaction begun for an insert; a table whose key has no columns; and an update through a view over a table with a nil in its key. No test was added: none of these failed, and the reproduction covers the code they share.
- *Tests.* Each reproduces the defect at a layer that shows it. None was cut.
- *Documents.* The case counts in `AGENTS.md` (29 and 38) and the 9 files in `compiler-defines.md` were measured again and are right. Byte-order marks and line endings of every changed file are as they were.

**The two callers the implement stage left untested cannot run today**, so neither is a defect:

- `ServerTransaction.cs`, the key comparison for deferred row checks, is compiled only under `INCLUDEKEYVALUECOMPARISON`, which nothing defines.
- `TableNode.EnsureModifyNodes` serves `ExecuteDeviceInsert`, `ExecuteDeviceUpdate` and `ExecuteDeviceDelete`, whose only other mentions are in a comment.

**Tripwires.** Both would go wrong over a nil in a key if they were ever brought into use; a `NOTE:` at each site says so and what to use instead. The implement stage's own `NOTE:`, about scanning an in-memory table, is at `BuildFindByKey`.

**Not examined:** the four `BuildKeyEqualExpression` calls in `libraries/System.Internet/Source/RESTNodes.cs`, which find a row by a key given in a web request. They are outside this change.

**Major findings, new tickets:** none, because nothing found is wrong today.

**What was run.** `dotnet build Dataphor.slnx` (Debug), before and after the two comments: no errors. Then once, in four parallel runs before the comments were added, against SQL Server 2016 LocalDB and PostgreSQL 16; every run exited 0 and the statement-change check found nothing:

| Run | Result |
|---|---|
| all of `LiveDeviceTest` | 28 passed; the corpus case is Skipped, as it always is, with its recorded failures |
| all of `LivePGSQLDeviceTest` | 37 passed; the corpus case likewise |
| `ApplicationTransactionTest`, `StoredObjectNamesTest`, `RemoteEventHandlerCacheTest`, `QuotaDeleteCostTest`, `LoadedOperatorSourceTest`, `OutOfProcessClientTest`, `CursorTest`, `PartialCommitTest`, `*KeyEnforcementTest`, `MetadataTagNameTest` | 76 passed |
| coverage scripts: `*ApplicationTransactions`, `RemoteATOperatorEvaluation`, `Exceptions`, `*Constraint*`, `Transaction.*`, `KeyAffectingUpdate`, `JoinKeyInference`, `NilLibrary` | 70 passed, 5 Skipped (`Exceptions` is a recorded known failure; the others are three script fragments and `Transaction.Isolation.Run`) |

`check_notes.py`, `check_size.py`, `check_paths.py` and the documentation link check: no findings.
