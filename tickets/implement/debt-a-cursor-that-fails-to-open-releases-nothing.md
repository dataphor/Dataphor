description: When opening a cursor fails part-way, whatever it had already set aside is never handed back, for the life of the server process - an ordinary run-time error or a cancelled query in the middle of a union is enough to cause it. Fix it once, where every cursor is opened, so no kind of cursor can have the fault.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/TableValue.cs, src/engine/DAE/Runtime.Data/LocalTable.cs, src/engine/DAE/Runtime.Data/ExplodeTable.cs, src/engine/DAE/Runtime.Data/ProjectTable.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Data/UnionTable.cs, src/engine/DAE/Runtime.Data/AdornTable.cs, src/engine/DAE/Runtime.Data/ExtendTable.cs, src/engine/DAE/Runtime.Data/QuotaTable.cs, src/engine/DAE/Runtime.Data/RestrictTables.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/, docs/migration-notes/extensions-engine/value-ownership.md
repro: verified
----
## The fault

Every kind of cursor the engine opens is a `Table` (`src/engine/DAE/Runtime.Data/TableValue.cs`). `Table.Open` calls the subclass's `InternalOpen` and only then sets `_active`; `Table.Close` does nothing unless `_active` is set; `Table.Dispose(bool)` is a `Close`. Every subclass allocates in `InternalOpen` and releases in `InternalClose`, so when `InternalOpen` throws part-way nothing is released: the plan nodes' `try { table.Open(); return table; } catch { table.Dispose(); throw; }` (for example `UnionNode.InternalExecute`) reaches a `Close` that declines to run. Source cursors, rows, key rows and whole working buffers (`NativeTable`, `NativeMap`) are left behind, and any stream-backed value they hold is a stream the process's stream manager keeps for ever.

How an open fails part-way, in practice: any run-time error while a materializing cursor fills its buffer (a division by zero in a restriction on the right of a union, an operator that raises), a duplicate refused by a sort buffer over a key tagged `DAE.Enforced = "false"` (error 104242), and `Program.CheckAborted()` - which the populate loops call on every row - throwing when the user cancels a long query.

## Reproduction (measured 2026-12-18, Debug layout, `dataphor d4 run --in-process`)

One `begin ... end` block, `L` and `R` being `System.Temp` tables `{ ID : Integer, B : Binary, key { ID } }`, `L` holding IDs 1-3 and `R` IDs 11, 0, 12:

```d4
var LBin : Binary := Binary('qrvM3Q==');
var LBefore : Integer := StreamCount();
var LI : Integer := 0;
while LI < 3 do
begin
	try
		var LCursor : cursor(typeof(L add { LBin X })) := cursor((L add { LBin X }) union ((R where (10 div ID) > 0) add { LBin X }));
		LCursor.Close();
	except
		on E : Error do ;
	end;
	LI := LI + 1;
end;
// StreamCount() is now LBefore + 3: one stream left behind per failed open.
```

Result: `before 1 after3FailedUnions 4`. The same union with the failing restriction replaced by `ID > 0` opens and closes balanced, and the same failure through an engine-side sort (`((L where (10 div (ID - 3)) > -100) add { LBin X }) order by { ID desc }`) is balanced, because `SortTableBase.InternalOpen` was fixed in place by `decide-what-an-unchecked-uniqueness-rule-promises`. That the failed sort balances also rules out the cursor's own stack snapshot as the leak: the same cursor path is taken in both. Two observations to keep the test honest: a `Binary` value stored in a memory-device table column is not stream-backed (a union over the plain `B` columns leaks invisibly - `StreamCount()` stays 0), so the reproduction carries a stream-backed variable into the rows through `add`; and the error must actually be raised, so the test asserts it was.

## The design

### The seam

`Table.Open` tears down a cursor whose `InternalOpen` threw, before rethrowing:

```csharp
public void Open()
{
	if (!_active)
	{
		#if USETABLEEVENTS
		DoBeforeOpen();
		#endif
		try
		{
			InternalOpen();
		}
		catch
		{
			CloseAfterFailedOpen();
			throw;
		}
		_active = true;
		#if USETABLEEVENTS
		DoAfterOpen();
		#endif
	}
}

// Runs InternalClose over a cursor whose open threw. The open's error is the one the caller gets: a failure here is
// logged to the server log where the cursor has a program to reach it through, and otherwise dropped.
private void CloseAfterFailedOpen()
{
	try
	{
		InternalClose();
	}
	catch (Exception closeError)
	{
		if (_program != null) ... _program.ServerProcess.ServerSession.Server.LogError(closeError) ...  // itself guarded
	}
}
```

`_active` stays false, so a later `Close` or `Dispose` does not run the teardown a second time. Logging follows the existing pattern (`ServerProcess.ServerSession.Server.LogError(e)`, as in `MemoryDevice.cs` and `ApplicationTransaction.cs`); a table built without a program (`LocalTable`, and anything built with only a value manager) has no server to log to, and the secondary error is dropped. Wrap the log call so a failure in logging cannot replace the open's error either. Do not wrap the original in a new exception type or change its code: callers and coverage scripts match on it.

The contract this creates goes in the XML doc comments on `Table.InternalOpen` and `Table.InternalClose`, which is where the author of the next subclass meets it: `InternalClose` is called after an `InternalOpen` that threw, so it must test each field before releasing it and null it after; `InternalOpen` need not catch its own failures. No architecture page: `docs/architecture/value-lifetime.md` is at 1,495 of its 1,500 words, and the rule belongs at the two methods it governs.

### The teardown audit (done during planning - verify, do not redo)

Every `InternalClose` override that the seam will now call on a half-open cursor, read 2026-12-18:

- **Already safe** - each field null-tested, released and nulled: `AdornTable`, `AggregateTable`, `DifferenceTable` with `SearchedDifferenceTable` and `ScannedDifferenceTable`, `ExtendTable`, `ConditionedTable` (`JoinTables.cs`; `SearchedWithoutTable` adds only an open), `ProjectTable`, `QuotaTable`, `RenameTable`, `RestrictTable` with `FilterTable`, `ScanTable` and `SeekTable`, `SortTableBase`, `DistinctTable` (its `_enumerator` is a `Dictionary<,>.Enumerator` struct whose default `Dispose` does nothing), `BrowseTable` (`_tables` is a `DisposableList`, created in the constructor), `TableScan` (`TableValue.cs`), `UnionTable`, `CatalogDeviceTable` (`src/engine/Server/Device.Catalog/CatalogDeviceTable.cs`) and `SQLTable` (`libraries/SQLDevice/Source/SQLDevice.cs`). `OnTable` in `SystemTableValues.cs` is inside `#if OnExpression`, which nothing defines, and is not compiled.
- **`LocalTable.InternalClose`** (`LocalTable.cs`) dereferences `_scan` unguarded: guard it. Without the guard a failed `Scan` construction would raise a null reference from the new handler (logged and dropped, but still wrong).
- **`ExplodeTable.InternalClose`** loops over `_sourceTables` unguarded: guard it for an open that failed before the stack was built.

### Arms found during the audit, fixed in the same change

These are the same fault - something taken and never given back on a failure or a close - at sites the seam cannot reach, each with a local, obvious fix:

- **`ProjectTableMap.InternalClose`** (`ProjectTable.cs`, the class `ProjectNode.InternalExecute` builds when `EqualitySorts != null`) never drops `_map`, on any close, failed or not; `DistinctTable.InternalClose` shows the shape. Add `if (_map != null) { _map.Drop(Manager); _map = null; }`.
- **`ExplodeTable.PushSourceTable`** holds objects in no field while it works. In the child branch, `parentRow` and `table` leak when `Node.Nodes[2].Execute` or `table.IsEmpty()` throws; in the root branch, `_rootTable` leaks when `IsEmpty()` throws, because it is not on `_sourceTables` yet and the pop loop in `InternalClose` never sees it. Dispose whatever was taken before rethrowing. This path runs on every `Next`, not only the open.

### The per-subclass handlers the seam makes redundant

Delete the local `catch { ...Dispose(); throw; }` blocks in `AdornTable.InternalOpen`, `ExtendTable.InternalOpen`, `QuotaTable.InternalOpen`, `RestrictTable.InternalOpen`, `UnionTable.InternalOpen` and `SortTableBase.InternalOpen` (`OrderTables.cs`). Each releases a subset of what its `InternalClose` releases, and three of them (`AdornTable`, `RestrictTable`, `UnionTable`) dispose a source table without nulling the field, so with the seam in place that table is disposed twice - harmless today only because `DataValue.Dispose` checks `_manager`. A partial handler next to a seam that does the whole job is the wrong example for the next author. Replace `SortTableBase`'s comment, which describes exactly the fault this ticket fixes, with a pointer to `Table.Open`. Leave the plan nodes' `catch { table.Dispose(); throw; }` around `Open` alone: they dispose the cursor object itself.

### What is deliberately not changed

- **A failed reset.** The default `InternalReset` is `Close(); Open();`, so after this change a reopen that fails leaves the cursor inactive with everything released. The overriding resets (`SortTableBase`, `UnionTable`, `DistinctTable`) leave the cursor active when they fail part-way, so its eventual `Close` releases everything; their `_scan.Dispose()` without nulling is harmless because `Scan.Dispose` is a `Close`. No change.
- **Compatibility.** No D4 behaviour, error code or class name changes: the caller gets the same error as before, and the only difference is what is released.

## Edge cases & interactions

- **Teardown runs once.** `_active` is false after a failed open, so the `Dispose` the plan node then makes is a no-op; the handler is the only teardown. Verified by the C# case below.
- **A teardown that throws** does not replace the open's error, and is logged where `_program` is set. Verified by the C# case below.
- **Cancellation.** `Program.CheckAborted()` throwing inside a populate loop is now released like any other failure. By inspection: it is an ordinary exception through the same `catch`.
- **Derived opens.** Subclasses whose `InternalOpen` calls `base.InternalOpen()` and then allocates (`SearchedDifferenceTable`, `ScannedDifferenceTable`, `FilterTable`, `ScanTable`, `SeekTable`, `SearchedWithoutTable`) get the most-derived `InternalClose`, which calls the base one. By inspection.
- **`ScanTable` with a contradiction** skips `base.InternalOpen()`; its `InternalClose` guards every field. By inspection.
- **Catalog device cursor** failing after `BeginTransaction`: the handler now disposes cursor, command and connection, which is what a successful close already does. By inspection.
- **A custom C# `Table` subclass in an extension** now has `InternalClose` called on a half-open cursor; one that assumes a complete open throws there, which is logged and dropped, and the open's error still reaches the caller. Migration note below.
- **Thread safety.** A cursor is used by one process at a time; the handler adds no shared state.

## Tests

- **Reproduction, a new coverage script** `CursorOpenFailure.d4` in `tests/libraries/TestFramework.Coverage.Scripts/Documents/`, with a manifest entry `pass` (entries sorted by ordinal: between `CursorLibrary` and `Cursors`). Write it as one statement per block over `System.Temp` tables it creates and drops, measuring `StreamCount()` relative to its own starting value. Blocks: (1) the union above, asserting the error was raised and the count is unchanged afterwards - this fails at HEAD with a difference of 3; (2) the same failure through an engine-side sort, which pins `SortTableBase` once its local handler is deleted; (3) the union with the restriction that does not fail, as the control that shows the instrument sees a balanced cursor. Header comment: what it reproduces and why the values come from a stream-backed variable rather than a table column (see *Reproduction*). Confirm it fails at HEAD before the fix (the memory route: build `DAE.csproj` in a HEAD worktree and swap the one assembly, or run the CLI script above), and record that in the handoff.
- **The seam's branching, one C# case** in a new `tests/DAE.Server.Tests/TableOpenFailureTest.cs` on `InProcessTestFixture`: a private `Table` subclass built with the protected `Table(IValueManager, Schema.ITableType)` constructor (`Process.ValueManager`, as `ContainerValueOwnershipTest` gets it) whose `InternalOpen` throws one exception and whose `InternalClose` counts its calls and throws a second. Assert `Open` throws the first, `InternalClose` ran exactly once, `Active` is false, and `Dispose` afterwards does not call `InternalClose` again. No test for `LocalTable`, `ExplodeTable` or `ProjectTableMap`: the guards are null checks, and the coverage scripts below run those classes' normal paths.

## Migration note

One entry on `docs/migration-notes/extensions-engine/value-ownership.md` (3,422 of 4,000 words; `extensions-engine.md` itself is at 3,849 and has no room): `Table.Open` now calls `InternalClose` when `InternalOpen` throws, and keeps the open's error; `Look for` `InternalOpen`, `InternalClose`; what to do: a custom `Table` subclass's `InternalClose` must tolerate fields its `InternalOpen` never set, and its `InternalOpen` need no longer clean up after itself. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.

## Targeted tests for the implement stage

Build `Dataphor.slnx`, then: the new script and `TableOpenFailureTest`; the coverage scripts over the touched classes - `Orders`, `Sorts`, `Explode`, `TestProject`, `TestAdornedConstraints`, `Cursors`, `CursorLibrary`, `StreamValues`; and the fixtures `CursorTest` and `ContainerValueOwnershipTest`. For example `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=CursorOpenFailure|Name=Orders|Name=Sorts|Name=Explode|Name=TestProject|Name=TestAdornedConstraints|Name=Cursors|Name=CursorLibrary|Name=StreamValues|FullyQualifiedName~TableOpenFailureTest|FullyQualifiedName~CursorTest|FullyQualifiedName~ContainerValueOwnershipTest"`. Read the exit code, not the summary line (the statement-change check reports in a fixture teardown).

## TODO

- Change `Table.Open` as above, with `CloseAfterFailedOpen`, and write the contract into the doc comments on `InternalOpen` and `InternalClose`.
- Guard `LocalTable.InternalClose` (`_scan`) and `ExplodeTable.InternalClose` (`_sourceTables`).
- Drop `_map` in `ProjectTableMap.InternalClose`.
- Release what `ExplodeTable.PushSourceTable` took when it throws, in both branches.
- Delete the local handlers in `AdornTable`, `ExtendTable`, `QuotaTable`, `RestrictTable`, `UnionTable` and `SortTableBase`; replace `SortTableBase`'s comment with a pointer to `Table.Open`.
- Add `CursorOpenFailure.d4` and its manifest entry; show it fails at HEAD.
- Add `TableOpenFailureTest`.
- Add the migration note and run both docs checks.
- Preserve each file's tabs, CRLF line endings and byte-order mark state.
- Build, run the targeted set above, and name the filters in the handoff.
