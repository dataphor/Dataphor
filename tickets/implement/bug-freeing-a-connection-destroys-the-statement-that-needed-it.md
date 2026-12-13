description: When a session has to take a database connection back from a query that is still reading, and reading the rest of that query fails, the failure is reported against the statement that wanted the connection - which never ran, although it had nothing wrong with it. Report it against the abandoned query instead, where the next read already finds it.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/SQLDevice/Source/SQLDevice.cs, libraries/SQLDevice/Source/SQLDeviceCursor.cs, tests/libraries/TestFramework.SQLRecorder/Source/Recorder.cs, tests/libraries/TestFramework.SQLRecorder/Source/RecordingConnection.cs, tests/libraries/TestFramework.SQLRecorder/Source/RecorderNodes.cs, tests/libraries/TestFramework.SQLRecorder/Documents/Register.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, docs/modernization-plan/known-defects.md, docs/migration-notes/devices-and-connections.md
difficulty: medium
repro: verified
----
## The invariant

A device session holds one connection to the database for the statements it runs inside a transaction. When a statement needs that connection and a query is still reading from it, the session takes the connection back: it tells the reading query to let go, keeps what the query needs in order to be resumed later, and hands the connection to the new statement. That is the **cursor switch**, at `SQLDeviceSession.RequestConnection` in `libraries/SQLDevice/Source/SQLDevice.cs`, and the rule it has to obey is:

> **Taking a connection back from one query must never fail the statement that wanted it.** The statement being served has nothing to do with the query being set aside, and a failure in setting that query aside is not its failure to report.

`bug-a-failed-device-query-breaks-the-next-statement` (K53) established half of that rule: a query the server had *refused* was left holding the connection, the next statement's cursor switch failed trying to let go of it, and exactly one innocent statement was destroyed per refused query. One way of failing is left, and this ticket closes it.

## What is left, and it is measured

Setting a query aside is not free for every kind of query. A query read with a **static** cursor promises that the rows it has not reached yet will still be there when it is resumed, so before the connection goes the device reads the whole rest of the result into its own buffer - `EnsureStatic` in `libraries/SQLDevice/Source/SQLDeviceCursor.cs`, which calls `FetchNext` with no buffer limit. That read goes to the database like any other, and it can fail: the row the query has not reached yet is the one the server refuses (a division by zero, a conversion it cannot make, a value out of range), or the connection has died, or the transaction has already been thrown away.

When it fails, the failure comes out of the cursor switch and lands on the statement that asked for the connection - before that statement has reached the database at all.

**Measured in-process on 2026-12-13, with no database server anywhere.** Twelve rows behind a static cursor over a one-column device table, a device `insert` inside the loop that reads it, and the thirteenth fetch refused:

```
iteration 1: FAILED: [Exceptions occurred while attempting to validate insert transition for constraint "KeyID" defined on table "MSSQLDevice.Repro".]
    <- [Runtime error: Exceptions occurred while executing SQL command.] <- [Exceptions occurred while executing SQL command.] <- [REFUSED FETCH after 12 rows]
iteration 2: SUCCEEDED  (… through iteration 12)
the loop itself ended with: Runtime error: This cursor can no longer be read because the target system refused a fetch on it.
```

Two things that result says. The refusal of the *abandoned* query is reported against the `insert`, four levels down its error chain, and the recording of what the connection was actually asked to run shows that the `insert` of iteration 1 produced **nothing at the connection at all** - not even the key check the engine does before an insert, because the failure happens inside `RequestConnection`, before any command is created. And the abandoned query is correctly out of service: the loop's next read of it raises error 126127, *This cursor can no longer be read because the target system refused a fetch on it*, which is K53's own new error.

**How reachable this is.** The switch is the only caller of the cursor's release that can make `EnsureStatic` read: every other caller either passes the flag that skips it (`SQLDevice.cs:4045`, `:4083`, `:4110`, `SQLDeviceCursor.cs:115`, `:688`) or reaches it only once the query has read its last row, where it does nothing (`SQLDeviceCursor.cs:647`, the browse-isolation release at end of file). A static device cursor needs no one to write `type static`: `InsertNode`, `UpdateNode` and `DeleteNode` each push a static cursor context over their target (`src/engine/DAE/Runtime.Instructions/TableNodes.cs:426`, `:440`, `:466`, `:479`, `:746`, `:805`, `:1106`, `:1142`), and a `var` operand does the same (`ImperativeNodes.cs:1137`), so a multi-row `update` or `delete` of a device table reads its target through exactly this kind of cursor. What makes the defect uncommon is not the static cursor but needing the *rest* of one to fail.

## The correction

Two arms, both in `SQLDeviceSession.RequestConnection`. The whole of the first is already measured as working (see *What was measured*, below).

**Withhold the failure of setting a query aside - unless the transaction went with it.**

```csharp
if (connectionHeader.DeviceCursor != null)
{
    try
    {
        connectionHeader.DeviceCursor.ReleaseConnection(connectionHeader);
    }
    catch
    {
        // The query being set aside is out of service either way and nothing can read it again without being told so
        // (error 126127), so its failure is not this statement's to report. What cannot be withheld is a transaction
        // that went with it: the statement being served cannot run in a transaction the database has thrown away.
        if (TransactionFailure)
            throw;
    }
}
```

Why withholding is sound, and why the guard. Three things had to be true and each was checked rather than assumed.

- **Nothing is left believing it read a whole table when it read part of one.** `FetchNext`'s failure path sets the cursor's `_failed` flag before it rethrows, and every later read of that cursor raises 126127 instead of reporting end of file. `_eOF` is only ever set by the cursor reaching its last row. The measurement above shows this from the outside: the rows that had been buffered before the refusal were still read, and the read after them raised.
- **The rows it had not reached were rows nobody had asked for yet**, by the definition of the buffer: the reader is positioned inside what has already been fetched.
- **A doomed transaction is not withheld.** `FetchNext` passes its exception through `DeviceSession.WrapException` (`src/engine/DAE/Schema/Device.cs`), which for a transaction failure sets `ServerProcess.StopError`, and `ServerProcess.EndTransactionalCall` rolls back every level when that flag is set - so the engine does learn of it through the flag even if the exception is swallowed. The guard is still the right call rather than redundant: without it the statement being served would *report success* and then have its work rolled back out from under it at the end of its own transactional call, and the application would be told nothing. With it the statement fails with the device's transaction-failure error, which is what the transaction's state actually warrants. `TransactionFailure` is the device session's own flag, set from the connection's, and it is how `bug-a-doomed-sql-server-transaction-goes-unnoticed` (K54) made the device notice a transaction SQL Server had thrown away - so this reuses the mechanism the project has already settled on rather than inventing a second one.

**Tolerate a connection header whose connection has already gone.** Withholding reaches code the throw below used to protect. When the failing fetch's own cleanup disposed the header - `ReleaseFailedCursor` calls the session's `ReleaseConnection(connection, true)`, whose execute-pool branch disposes the header when `!Device.UseTransactions || Transactions.Count == 0` - `SQLConnectionHeader.Dispose` nulls its `Connection`, and `DisposableList` removes a disposed item from its pool through the `Disposed` event. The line after the switch then dereferences that null:

```csharp
// If the connection is closed, throw out the connection
if ((connectionHeader.Connection == null) || !connectionHeader.Connection.IsConnectionValid())
{
    if (isBrowseCursor)
        _browsePool.SafeRemove(connectionHeader);
    else
        _executePool.SafeRemove(connectionHeader);

    if (connectionHeader.Connection != null)
        connectionHeader.Dispose();
    connectionHeader = RequestConnection(isBrowseCursor);
}
```

`SafeRemove` rather than `Remove` because a header the pool has already dropped is not in it, and `BaseList.Remove` is `RemoveAt(IndexOf(value))`, which on a missing item removes at -1. For a header that is still in its pool - every case that reached this code before - the two are identical.

This arm is a guard, not a fix for something measured: the measurement above shows the header **is not** disposed in the ordinary case, because a statement runs inside a device transaction and iterations 2 to 12 went on using the same connection. It is needed for a device defined with `UseTransactions = "False"`, and it costs two lines. Do not widen it into a general audit of disposed-but-pooled headers; `DisposableList` already handles that.

**What not to do.** Do not throw the connection out unconditionally on a failed release. Inside a transaction that discards the database transaction the statements so far are in, and `AddConnection` would quietly begin a fresh one - silent loss of atomicity, which is worse than the misreported error. And do not touch the buffering: not promising resumability for a static cursor is a device behaviour change, not a bug fix, and bigger than this ticket.

**One thing to decide deliberately rather than inherit.** `FetchNext` yields to process abort (`ServerProcess.CheckAborted`) inside the same `try`, so an abort raised while the rest of a static cursor is being buffered is one of the things the new `catch` swallows. The abort state is sticky, so the statement is aborted at its next yield rather than never - but say so in a comment, or rethrow it alongside the transaction-failure case if the extra statement is judged too much.

## The test

**The reproduction belongs at the lowest layer that shows it, and that layer needs no database server.** The ticket this came from asked for a live SQL Server case in the shape of `LiveDeviceTest.ARefusedQueryDoesNotBreakTheNextStatement`. That is no longer the cheapest honest reproduction, and it is the weaker one: the measurement above runs in process through `TestFramework.SQLRecorder`, whose `RecordingConnection` is a real `SQLConnection` that records what a device asks of a database instead of opening one, so the whole of the shared `SQLDevice` code under test runs for real and only the database is absent. It also chooses *which* fetch is refused, which a live case can only arrange by contriving a table whose eleventh row divides by zero. It runs in CI, where a live case is ignored for want of a server. A live case is not required by this ticket; if one is added anyway it is an extra, not the reproduction.

**What the recorder needs.** Its canned cursor answers one row of one integer column today (`Recorder.ArmCursor(fragment, columnName, value)`). Add a second kind of arming - a cursor that answers a given number of rows, the value of each being its own ordinal, and then refuses the next fetch:

- `CannedCursor` carries the row count and whether the fetch after them is refused; `RecordingCursor` counts the rows it has answered and throws on the fetch past them, with a message a test can assert on.
- `Recorder.ArmRefusingCursor(fragment, columnName, rowCount)` beside `ArmCursor`, and a `SQLRecorderArmRefusingCursorNode` beside `SQLRecorderArmCursorNode`, declared in `Documents/Register.d4` in the same shape as the operator already there.
- Keep the recorder's bargain: it answers nothing it has not been told to answer, and the knowledge of what the engine asks for stays in the caller. The `NOTE` at `RecordingCommand.InternalOpen` about multi-*column* typed rows being a database rather than a recorder still stands and is untouched - this is more rows of the one column it already serves.

**The case.** A `[Test]` on `DeviceTranslationGoldenTests` (`tests/DAE.Server.Tests`), beside `ReadingADeviceTableIsRefusedRatherThanAnsweredWithNothing`, which is the behaviour case that fixture already carries. Putting it there costs nothing and buys the thing K53's reproduction had to add a second fixture for: the fixture has two subclasses, so the shared device change is held to this behaviour on **both** the SQL Server and the PostgreSQL device. Add a sentence to the fixture's remarks saying it carries a case about connection management as well as translation.

The shape, measured as the one that reproduces:

- A table of one Integer column in the device under test, created by the test (`{ ID : Integer, key { ID } }`); the canned cursor answers one column, so a wider table cannot be read through it.
- Arm the key check first and the table read second: `FindCannedCursor` returns the first arming whose fragment the statement contains, the key check's select contains the table's name, and the table read's does not contain `case when not(exists(`. So `SQLRecorderArmCursor('case when not(exists(', 'dummy1', 1)` then `SQLRecorderArmRefusingCursor('"<table>"', 'ID', 12)`.
- One statement, one session, one transaction - the fixture's own single process gives the session, and a statement runs inside a device transaction: `foreach row in <table> capabilities { navigable } isolation none type static do begin insert table { row { … } } into <table>; end;`, each insert wrapped in `try … except on E : Error do` so the loop records what happened rather than ending. `type static` has to be written: a cursor definition that does not specify a type is **dynamic** (`CursorDefinition._cursorType` defaults to `CursorType.Dynamic`), and `EnsureStatic` then does nothing. Twelve rows and a buffer of ten (`SQLDeviceCursor.DefaultBufferSize`) put the refused fetch past the first buffer fill, which is what makes the switch read.

What it must assert, both halves:

- **The statement that wanted the connection ran.** The first iteration's insert succeeds, and `SQLRecorderStatements()` carries its key-check `OPEN` and its `insert into` `EXECUTE`. Assert on the recording, not only on the absence of an exception: before the fix the first iteration reached the connection with nothing whatever, so the recording is the sharpest statement of the defect.
- **The abandoned query is out of service.** The loop's next read past the buffered rows raises error 126127. Assert the code, not the text: error codes are a compatibility surface.

Nothing else: one case for one behaviour. Do not add a case for the second arm of the correction - a `UseTransactions = "False"` device is a device definition this fixture does not have, and the arm is a two-line guard against a dereference, which is what the first case would have hit had it been needed.

## What was measured, and how to measure it again

All of it on 2026-12-13, in process, no database server, nothing in the tree changed. The route is the one `driving the engine by hand` describes, with two assemblies built out of tree and swapped into a copy of the layout's `Libraries`:

- Copy `tests/libraries/TestFramework.SQLRecorder/Source` (with `Properties/AssemblyInfo.cs` - the engine finds the library's registration through its `DAERegister` assembly attribute and fails with *Register class name not found in assembly* without it) and `libraries/SQLDevice/Source` to a scratch folder, each with a project file that references `artifacts/layout/debug/bin/Alphora.Dataphor.dll` and `Alphora.Dataphor.DAE.dll` directly and sets `GenerateAssemblyInfo=false`. Each builds in about three seconds.
- In the recorder copy, make `RecordingCursor.InternalNext` answer `-value` rows and then throw when the armed value is negative - the crude stand-in for `ArmRefusingCursor`, which is why the arming in the measurement reads `-12`.
- Copy `artifacts/layout/debug/Libraries` to the scratch folder, drop the two built assemblies over `TestFramework.SQLRecorder/` and `SQLDevice/`, and run `artifacts/layout/debug/bin/dataphor.exe d4 run <script> --in-process --instance repro --library-directory <copy> --instance-directory <temp>`.
- Set-up script: `EnsureLibraryRegistered` for `Connection`, `SQLDevice`, `MSSQLDevice` and `TestFramework.SQLRecorder`; `SetLibrary('MSSQLDevice')`; the golden fixture's own create-device statement with `"ConnectionClass" = "SQLRecorder.RecordingConnection"` and `ShouldDetermineVersion`, `ShouldEnsureDatabase`, `ShouldEnsureOperators` all `"False"`; `create table Repro in ReproDevice { ID : Integer, key { ID } };`.
- Measurement script: the `foreach … type static` above, closing with `raise Error('RESULT >> ' + LLog + ' RECORDED >> ' + SQLRecorderStatements())`, because `d4 run` prints nothing a script computes.

Three runs: the shipped device assembly, the unpatched out-of-tree build of it (identical result, which is what says the swap is sound), and the patched one.

| | shipped and unpatched-rebuild | with the first arm of the correction |
| --- | --- | --- |
| iteration 1's insert | fails, carrying the refusal of the other query four levels down | succeeds |
| what the connection was asked in iteration 1 | nothing | the key check and the insert |
| iterations 2 to 12 | succeed | succeed |
| the loop's read past the buffer | error 126127 | error 126127 |

## Docs this change owes

- **`docs/modernization-plan/known-defects.md`**: a new row, **K57**, in the shape of K53 and K54. State what was reported where, the correction's two arms and why withholding is sound, and that the reproduction is the recorder case rather than a live one. K56 is the last row today.
- **The same file's K53 row** says this defect "still reaches the statement that wanted the connection" and names this ticket. Close that sentence the way it already closes K54's: *fixed since*.
- **`libraries/SQLDevice/Source/SQLDeviceCursor.cs`**: the remarks on `ReleaseConnection` end by saying that `EnsureStatic`'s own fetch can fail, that the error reaches whoever called it, and that this ticket owns that. Rewrite that paragraph to say what is true after the change: the release can still raise, and the switch withholds it.
- **`docs/migration-notes/devices-and-connections.md`**: an entry, in the same commit, in the shape of the K53 one that is already there. An application can notice this: a statement that used to fail now runs, and the failure appears instead on the next read of the query that was set aside, as error 126127. The `Look for` cell has nothing literal for the behaviour itself - `126127` is what an application would contain if it tests for the new error - so use the `nothing literal - <how to tell instead>` form, telling the reader to go on whether the application catches an error from a device statement and then runs another one. Run `python tools/docs-migration-notes/check_notes.py` afterwards.
- No architecture page under `docs/architecture/` describes the connection pool or the cursor switch, so nothing there needs editing. Do not put this in the short root `docs/architecture.md`.

## TODO

- Extend `TestFramework.SQLRecorder` with a canned cursor that answers a given number of rows and then refuses the next fetch: `CannedCursor`, `RecordingCursor.InternalNext` and `InternalGetColumnValue`, `Recorder.ArmRefusingCursor`, `SQLRecorderArmRefusingCursorNode`, and the operator in `Documents/Register.d4`.
- Withhold a failed cursor switch at `SQLDeviceSession.RequestConnection`, rethrowing when `TransactionFailure` is set, with a comment saying why each half is so and what it means for a process abort raised inside the buffering.
- Make the connection-validity check after it tolerate a header whose connection has already gone: null check and `SafeRemove`.
- Rewrite the closing paragraph of the remarks on `SQLDeviceCursor.ReleaseConnection`, which currently names this ticket as owning the open half.
- Add the reproduction as a `[Test]` on `DeviceTranslationGoldenTests`, asserting both halves - the inner statement runs and its SQL is recorded; the next read of the abandoned cursor raises 126127 - and add a sentence to the fixture's remarks about carrying a connection-management case.
- Add the **K57** row to `docs/modernization-plan/known-defects.md` and close K53's "still reaches" sentence with *fixed since*.
- Add the migration-notes entry on `docs/migration-notes/devices-and-connections.md` and run `python tools/docs-migration-notes/check_notes.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests only: `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceTranslationGoldenTests"` - both device subclasses, which is where the new case and every existing case over the recorder live. Add `FullyQualifiedName~LiveDeviceTest` or `~LivePGSQLDeviceTest` only if a server is configured; they are ignored without one. No part commands: this is device and test-library code, not build or test infrastructure and not the lexer, parser or compiler. Name the filters used in the handoff.
