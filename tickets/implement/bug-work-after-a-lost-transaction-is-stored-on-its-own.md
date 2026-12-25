description: When a database throws a transaction away partway through a program and the program handles the error, whatever it writes next is saved permanently by itself, even though the program is told that everything was rolled back. Refuse that work, with the error that lost the transaction.
prereq: bug-a-nested-transaction-is-not-reflected-at-the-database
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerTransaction.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Connection/SQLConnection.cs, src/engine/DAE/Connection/SQLCommand.cs, src/engine/Server/Connection/MSSQLConnection.cs, src/engine/Server/Connection/MSSQLServerCursor.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLDeviceCursor.cs, tests/DAE.Server.Tests/LostTransactionTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/DeviceCoverageCorpus.cs, docs/architecture/devices/nested-transactions.md, docs/migration-notes/devices-and-connections/when-a-device-statement-fails.md
difficulty: hard
severity: wrong-result
likelihood: unusual
repro: verified
----
The fix was prototyped in a throwaway worktree and measured on 2026-12-24 against SQL Server 2016 LocalDB and PostgreSQL 16. The prototype's product code is at the end of this ticket. Nothing of it is in the tree.

## Reproduction

`A` and `C` are tables on a SQL Server device, and `C` holds one row whose `S` is `'abc'`.

```
begin
	insert table { row { 1 ID } } into A;
	try
		Execute('if Count(C where ToInteger(S) > 0) < 0 then raise Error("unreachable");');
	except on E : Error do var LX : Integer := 1; end;
	insert table { row { 2 ID } } into A;
end;
```

The statement fails with 114112, *Transaction failure on device "..."*, and `A` then holds row 2. The result is the same with the query written directly in the block, and with the second insert sent through `SQLExecute`.

## Causes

There are two, as the original ticket said, but on SQL Server both forms above take the second one. The original ticket attributed the `Execute` form to the first.

**1. The engine admits work after a loss.** When a call ends with a loss pending, `ServerProcess.EndTransactionalCall` rolls back every level, including those of the statements around it. What they do next runs with no transaction, or in one begun after the loss. Reproduced with no database server, on the memory device of `LostTransactionTest`.

**2. The SQL Server device misses a loss that a fetch meets.** `SqlTransaction.IsZombied`, the client's flag for a discarded transaction, is set when the error reaches the client in an `ExecuteNonQuery`. When it reaches the client in `SqlDataReader.Read`, the flag is still false in the catch and becomes true only when the reader is disposed (measured with a console program on Microsoft.Data.SqlClient 7.1.2). `SQLDeviceCursor.FetchNext` asks before it releases the cursor, so nobody hears of the loss. The next statement is given the completed transaction object, and the server runs it and commits it by itself. The loss is found at the commit, as 127125.

**3. Met along the way: `SQLQuery` loses the server's error.** When the server aborts the batch, `MSSQLServerCursor.CloseAndProcessFetchResult` unboxes a `@retval` that never arrived. The null reference replaces the server's error, and the application sees *A nil was encountered where a value was expected*. `SQLDeviceCursor` hides this by discarding release errors; `SQLQueryNode` does not. It also never passes a failure to `DeviceSession.WrapException`, so the engine does not hear of a loss there either.

## The rule

Once a device reports that the transaction is lost, all device work, reads included, is refused with the failure that lost it (114112, with the server's error under it) until one of these:

- the outermost level has been rolled back by the program or the client itself;
- a program that began the lost transaction itself begins another (implicit transactions off);
- the outermost call has ended. The next statement starts afresh.

A rollback is never refused. No error code is new.

| Situation | Now | With the rule |
|---|---|---|
| Handler, then a write, in the same statement | write stored by itself | refused |
| Handler begins and commits a transaction of its own, implicit transactions on | stored, although the statement reports that all was rolled back | refused |
| Implicit transactions off, the program's own transaction lost, no new one begun, then a write | stored | refused |
| The same, but a new transaction begun first | works | works |
| The client's commit fails because a deferred handler met the loss, and the client commits again | commits a lost transaction | 114112; the client's rollback works |

## Design

**Where the loss is recorded.**

- `ServerTransaction.LossCause`, on the outermost level, set by `SetStopError`. It ends with that level, so it survives the client's next call, which the stop error does not, and goes when somebody rolls back. `CheckTransactionNotLost` reads it in place of the stop error's cause. This is what closes the second-commit arm.
- `ServerProcess._callLossCause`, for the rest of a call whose levels were already rolled back. Cleared where the outermost call begins, in `RunAsTransactionalCall`, and beside `_transactionLossCause` in `InternalBeginTransaction`.

**Where work is refused.** The seams that refuse work on a half-committed level already exist: `DeviceSession`'s four work methods, `AcquireCatalogStoreConnection` for a write, and `RemoteConnect`. `ServerProcess.CheckNotHalfCommitted` gains the new test, after its own, so 106213 keeps precedence. It should be renamed, since it answers a wider question; `CheckTransactionAcceptsWork` is a suggestion. The method is public and new in 4.0, and no document tells an extension to call it.

**One seam is missing.** `SQLExecute`, `SQLQuery`, deferred column reads and the public `Connection` property reach a SQL connection without passing any of those. `SQLDeviceSession.RequestConnection` is behind all four, so the check goes at its top. This makes 106213 hold for them too.

**The connection.**

- `SQLConnection.IsTransactionDiscarded` is a new protected virtual, false unless overridden. `MSSQLConnection` answers from the client's flag.
- `TransactionFailure` includes it, so every existing caller gets a current answer. `FetchNext` asks again after it has released the failed cursor.
- `SQLCommand.Execute` and `Open` refuse with 127125 when it is true. This is the backstop for a loss nobody has noticed, and it protects the SQL Server catalog store, which has no device session above it.
- It is a separate question from `_transactionFailure` on purpose. PostgreSQL's connection sets that field for an aborted transaction, which the server can still give back usable through a savepoint.

**`SQLQuery`** passes its failures through `WrapException`, as `SQLExecute` does, after the cursor has been disposed. `MSSQLServerCursor` treats a missing `@retval` as a cursor the server has already closed.

## Decisions taken, and what is left alone

- **Direct loss, then the program rolls back every level itself, then writes.** Allowed, and the write is stored. The program ended the transaction on purpose, and the same program without a loss does the same.
- **Implicit transactions off, transaction left open and lost inside an `Execute`, statement succeeds.** The client's *next* statement still runs with no transaction. The engine cannot tell this from a program that cleaned up on purpose; the prerequisite's review recorded the same limit. Put a `NOTE:` at the field.
- **Reading on from a cursor that was already open** is not refused at the engine's seams, as with 106213. On a SQL device it is refused only when the cursor needs a connection again.
- **A begin is not refused**, only work in it. Check one case while there: a client's transaction is lost in an `Execute` and the handler then calls `BeginTransaction()` without ending it. The statement fails, but that level is above nothing the client had and may stay open on the process. If so, roll it back with the rest.

## The device corpus

`TestDevice` handles the device error and then writes its result row, which is now refused. As the original ticket required, the corpus is not edited and `DeviceCoverageCorpus` takes the verdict from the error the statement raises: a check that recorded nothing and whose statement raised 114112 is a failed check with that error as its message. A check that recorded nothing and raised nothing must still fail the run.

Measured with that in place, the failing checks are the same ones, ID for ID, as in the logs of the prerequisite's implement stage: 63 of 962 on SQL Server and 64 of 936 on PostgreSQL. (The `MSSQLServerCursor` change was added after this run.) Fourteen SQL Server checks change their text:

- The twelve string conversions showed *The server has discarded this transaction* and now show the server's own error, which has three forms. The first entry of `LiveDeviceTest.KnownFailureFamilies` has to follow, or the fixture fails.
  - 893, 894, 936, 937, 978, 979: *Conversion failed when converting the nvarchar value '...' to data type tinyint* (or *int*, *smallint*).
  - 915, 916, 953, 954: *Error converting data type nvarchar to numeric* (or *bigint*).
  - 959, 960: *Cannot convert a char value to money. The char value has incorrect syntax.*
- 1001 and 1003 have the server's same error, now under 114112.

A later entry already matches `Conversion failed when converting`, for 1001 and 1003. Keep the families distinct, so that each still reports itself going away; 1001 says *date and/or time* and 1003 says *varchar value*. The old roll-up printed the innermost message first; keeping that order for these keeps the report readable.

## Tests

In `LostTransactionTest`, no server needed. All but the direct form fail on the unmodified code:

- a write after the loss, in the direct form and three `Execute` forms (a plain write, a write in another `Execute`, a write in a transaction the handler begins);
- the program's own lost transaction admits no work until another is begun, and the next statement works;
- the client's second commit is refused with 114112, so is a statement after it, and the rollback then works.

`AProgramThatRetriesItsOwnTransactionSucceeds` needs one change, and it is not a weakened assertion. Its direct case writes to a table inside the lost transaction before rolling it back, which is exactly what the rule refuses. The case is there to show that a nested call does not roll back what the program is about to end itself, so the call can be one that touches no device, such as `Execute('var LX : Integer := 1;');`.

In `LiveDeviceTest`, beside `ADoomedTransactionIsNotReportedAsSuccessful`: a write after the loss, through D4 and through `SQLExecute`, each with the loss met directly and in an `Execute` (4 cases, each stored the row before the fix); and a loss met in `SQLQuery` reports *Conversion failed* and nothing written after it is stored (2 cases, both failed before). `SQLQuery` needs its device as `Name("...")`; a plain string picks another overload.

## What was run on the prototype

| Set | Result |
|---|---|
| `LostTransactionTest`, `TransactionBeginTest`, `PartialCommitTest`, `ConnectionTransactionLevelTest`, `ImplicitTransactionSwitchTest`, `FailedRegistrationCleanupTest`, `RolledBackDropTest`, `DeferredDeviceStopTest`, `SQLiteStoreContractTests`, `ApplicationTransactionTest` | 79 passed |
| `~DeviceTranslationGoldenTests`, `Name~Transaction.`, `CatalogRollbackSnapshotTest`, `DeviceShutdownTest` | 142 passed, 4 skipped |
| `LiveDeviceTest` without the corpus case | 23 passed |
| `MSSQLStoreContractTests`, `MSSQLTextParameterTest`, `MSSQLBinaryParameterTest`, `MSSQLSpatialColumnReadTest` | 33 passed |
| `LivePGSQLDeviceTest`, `PGSQLStatementSavepointTest`, `PGSQLStoreContractTests` | 64 passed, 1 skipped (the corpus roll-up) |
| `LiveDeviceTest`, the corpus case | failed, only because the recorded pattern above has to change |

The first and fifth rows ran before the `MSSQLServerCursor` change, which neither set reaches. Not run: ODBC and OLE DB connections, a custom device, and any server version but the two named.

The three sets that need no shared database can run at the same time. The SQL Server fixtures share fixed database names, so two processes must not run the same one at once. The corpus case took 2 to 3 minutes alone on each server and over 4 with the others running beside it.

## TODO

- Put in the engine half: `LossCause`, `_callLossCause`, the widened and renamed check, and its remarks. The remarks on `CheckNotHalfCommitted`, `RunAsTransactionalCall`, `CheckTransactionNotLost` and the `NOTE:` in `InternalBeginTransaction` all describe the old behaviour in part.
- Put in the SQL half: `RequestConnection`, `SQLQueryNode`, `FetchNext`, `IsTransactionDiscarded`, the two checks in `SQLCommand`, `MSSQLServerCursor`.
- Use `IsTransactionDiscarded` where `MSSQLConnection.IsTransactionFailure` repeats the same expression. Correct the two comments there that say an insert in a doomed transaction is thrown away with the rest, and that a command given the completed object breaks nothing: both are wrong for a loss met in a fetch.
- Settle the begin-after-a-loss case under *Decisions taken*.
- Add the tests, and check that each fails without the fix.
- Change `DeviceCoverageCorpus` and the fixture's patterns and comments. Correct the message named in the plan ticket `device-corpus-expectations-the-engine-contradicts`.
- Update *When the transaction is lost anyway* in `docs/architecture/devices/nested-transactions.md` (1,082 words on 2026-12-24, limit 1,500).
- Add a migration note to `when-a-device-statement-fails.md`: an error handler that writes to or reads a device table after such a failure is now refused where its write used to be stored; log after the statement has ended, or in a new transaction with implicit transactions off. Say that `SQLExecute` and `SQLQuery` are covered, and that a failed `SQLQuery` on SQL Server now reports the server's error. Correct the earlier entries on that page where they disagree. Run `check_notes.py` and `check_size.py`.
- Update the live case counts in `AGENTS.md`.
- Build, then run the sets above by filter, with both servers.

## Prototype

Product code only, with one line of context. Comments are minimal and the check still has its old name.

```diff
diff --git a/libraries/SQLDevice/Source/SQLDevice.cs b/libraries/SQLDevice/Source/SQLDevice.cs
index e850f4d1..94e70ac8 100644
--- a/libraries/SQLDevice/Source/SQLDevice.cs
+++ b/libraries/SQLDevice/Source/SQLDevice.cs
@@ -4031,2 +4031,4 @@ namespace Alphora.Dataphor.DAE.Device.SQL
 		{
+			ServerProcess.CheckNotHalfCommitted();
+
 			SQLConnectionHeader connectionHeader = isBrowseCursor ? _browsePool.AvailableConnectionHeader() : _executePool.AvailableConnectionHeader();
@@ -6204,2 +6206,3 @@ namespace Alphora.Dataphor.DAE.Device.SQL
 				LocalTable result = new LocalTable(this, program);
+				SQLConnection connection = deviceSession.Connection;
 				try
@@ -6216,3 +6219,3 @@ namespace Alphora.Dataphor.DAE.Device.SQL
 							SQLCursor cursor = 
-								deviceSession.Connection.Open
+								connection.Open
 								(
@@ -6251,6 +6254,7 @@ namespace Alphora.Dataphor.DAE.Device.SQL
 				}
-				catch
+				catch (Exception exception)
 				{
 					result.Dispose();
-					throw;
+					deviceSession.TransactionFailure = connection.TransactionFailure;
+					throw deviceSession.WrapException(exception);
 				}
diff --git a/libraries/SQLDevice/Source/SQLDeviceCursor.cs b/libraries/SQLDevice/Source/SQLDeviceCursor.cs
index 60da3ebd..f3eb22b5 100644
--- a/libraries/SQLDevice/Source/SQLDeviceCursor.cs
+++ b/libraries/SQLDevice/Source/SQLDeviceCursor.cs
@@ -655,5 +655,8 @@ namespace Alphora.Dataphor.DAE.Device.SQL
 				{
-					if (_connection != null)
-						_deviceSession.TransactionFailure = _connection.TransactionFailure;
+					SQLConnection connection = _connection;
+					if (connection != null)
+						_deviceSession.TransactionFailure = connection.TransactionFailure;
 					ReleaseFailedCursor();
+					if ((connection != null) && connection.TransactionFailure)
+						_deviceSession.TransactionFailure = true;
 					throw _deviceSession.WrapException(exception);
diff --git a/src/engine/DAE/Connection/SQLCommand.cs b/src/engine/DAE/Connection/SQLCommand.cs
index a407e7b7..af1fbe85 100644
--- a/src/engine/DAE/Connection/SQLCommand.cs
+++ b/src/engine/DAE/Connection/SQLCommand.cs
@@ -161,2 +161,3 @@ namespace Alphora.Dataphor.DAE.Connection
 			{
+				_connection.CheckTransactionNotDiscarded();
 				_connection.SetActiveCommand(this);
@@ -198,2 +199,3 @@ namespace Alphora.Dataphor.DAE.Connection
 			{
+				_connection.CheckTransactionNotDiscarded();
 				return InternalOpen(cursorType, cursorIsolationLevel);
diff --git a/src/engine/DAE/Connection/SQLConnection.cs b/src/engine/DAE/Connection/SQLConnection.cs
index 14e995db..6d515a7f 100644
--- a/src/engine/DAE/Connection/SQLConnection.cs
+++ b/src/engine/DAE/Connection/SQLConnection.cs
@@ -205,3 +205,12 @@ namespace Alphora.Dataphor.DAE.Connection
 		{
-			if (_transactionFailure)
+			if (TransactionFailure)
+				throw new ConnectionException(ConnectionException.Codes.TransactionDoomed);
+		}
+
+		/// <summary>Whether the target system has discarded the transaction in progress and would run a statement outside it.</summary>
+		protected virtual bool IsTransactionDiscarded { get { return false; } }
+
+		internal void CheckTransactionNotDiscarded()
+		{
+			if (InTransaction && IsTransactionDiscarded)
 				throw new ConnectionException(ConnectionException.Codes.TransactionDoomed);
@@ -376,3 +385,3 @@ namespace Alphora.Dataphor.DAE.Connection
 		/// <summary>Indicates that the currently active transaction has been rolled back by the target system due to a deadlock, or connection failure.</summary>
-		public bool TransactionFailure { get { return _transactionFailure; } }
+		public bool TransactionFailure { get { return _transactionFailure || (InTransaction && IsTransactionDiscarded); } }
 		
diff --git a/src/engine/DAE/Server/ServerProcess.cs b/src/engine/DAE/Server/ServerProcess.cs
index 940d74c4..5a3a1fc2 100644
--- a/src/engine/DAE/Server/ServerProcess.cs
+++ b/src/engine/DAE/Server/ServerProcess.cs
@@ -1398,4 +1398,4 @@ namespace Alphora.Dataphor.DAE.Server
 			CheckInTransaction();
-			if (_stopErrorCause != null)
-				ExceptionDispatchInfo.Throw(_stopErrorCause);
+			if (RootTransaction.LossCause != null)
+				ExceptionDispatchInfo.Throw(RootTransaction.LossCause);
 		}
@@ -1448,2 +1448,11 @@ namespace Alphora.Dataphor.DAE.Server
 				throw new ServerException(ServerException.Codes.TransactionCanOnlyBeRolledBack);
+
+			if (InTransaction && CurrentTransaction.InRollback)
+				return;
+
+			Exception lossCause = InTransaction ? RootTransaction.LossCause : null;
+			if ((lossCause == null) && (_transactionalCallDepth > 0))
+				lossCause = _callLossCause;
+			if (lossCause != null)
+				ExceptionDispatchInfo.Throw(lossCause);
 		}
@@ -1547,2 +1556,3 @@ namespace Alphora.Dataphor.DAE.Server
 			StopError = false;
+			_callLossCause = null;
 			_outermostCallHadTransaction = InTransaction;
@@ -1600,3 +1610,6 @@ namespace Alphora.Dataphor.DAE.Server
 				if ((_transactionalCallDepth == 0) || !_outermostCallHadTransaction)
+				{
 					_transactionLossCause = null;
+					_callLossCause = null;
+				}
 			}
@@ -2352,2 +2365,4 @@ namespace Alphora.Dataphor.DAE.Server
 				_stopErrorCause = cause;
+			if (InTransaction && (RootTransaction.LossCause == null))
+				RootTransaction.LossCause = cause;
 		}
@@ -2359,2 +2374,4 @@ namespace Alphora.Dataphor.DAE.Server
 
+		private Exception _callLossCause;
+
 		// Whether the outermost transactional call had a transaction, its own implicit one or the client's, when it began
@@ -2475,3 +2492,6 @@ namespace Alphora.Dataphor.DAE.Server
 				if (_transactionalCallDepth == 0)
+				{
 					StopError = false;
+					_callLossCause = null;
+				}
 				int nestingLevel = _transactions.Count;
@@ -2541,2 +2561,4 @@ namespace Alphora.Dataphor.DAE.Server
 							_transactionLossCause = _stopErrorCause;
+						if (_callLossCause == null)
+							_callLossCause = _stopErrorCause;
 					}
diff --git a/src/engine/DAE/Server/ServerTransaction.cs b/src/engine/DAE/Server/ServerTransaction.cs
index 0bb922c8..15ebed02 100644
--- a/src/engine/DAE/Server/ServerTransaction.cs
+++ b/src/engine/DAE/Server/ServerTransaction.cs
@@ -105,2 +105,5 @@ namespace Alphora.Dataphor.DAE.Server
 		
+		/// <summary>The device failure that lost this transaction; null unless a device has reported one. Kept on the outermost level, because a loss costs every level.</summary>
+		public Exception LossCause { get; set; }
+
 		private bool _inRollback;
diff --git a/src/engine/Server/Connection/MSSQLConnection.cs b/src/engine/Server/Connection/MSSQLConnection.cs
index c5c8375e..40906bdf 100644
--- a/src/engine/Server/Connection/MSSQLConnection.cs
+++ b/src/engine/Server/Connection/MSSQLConnection.cs
@@ -172,2 +172,4 @@ namespace Alphora.Dataphor.DAE.Connection
 
+		protected override bool IsTransactionDiscarded { get { return CanReadIsZombied(_transaction) && IsZombied(_transaction); } }
+
 		private void CheckNotZombied()
diff --git a/src/engine/Server/Connection/MSSQLServerCursor.cs b/src/engine/Server/Connection/MSSQLServerCursor.cs
index f16ae5f3..53613592 100644
--- a/src/engine/Server/Connection/MSSQLServerCursor.cs
+++ b/src/engine/Server/Connection/MSSQLServerCursor.cs
@@ -100,5 +100,8 @@ namespace Alphora.Dataphor.DAE.Connection
 			{
-				int returnCode = (int)command.GetParameterValue("@retval");
+				object returnCode = command.GetParameterValue("@retval");
 				switch (returnCode)
 				{
+					// A batch the server aborted returns no output parameters, and leaves no server cursor to close
+					case null:
+					case DBNull: _eOF = true; break;
 					case 16: _eOF = true; break;
@@ -115,4 +118,4 @@ namespace Alphora.Dataphor.DAE.Connection
 			// If we have not yet obtained the cursor, retrieve it (should only happen after reading the row of the open cursor call).
-			if ((_cursorHandle == 0) && command.ContainsParameter("@cursor"))
-				_cursorHandle = (int)command.GetParameterValue("@cursor");
+			if ((_cursorHandle == 0) && command.ContainsParameter("@cursor") && (command.GetParameterValue("@cursor") is int cursorHandle))
+				_cursorHandle = cursorHandle;
 		}
```
