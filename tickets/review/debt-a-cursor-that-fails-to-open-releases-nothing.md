description: When opening a cursor failed part-way, whatever it had already set aside was never handed back for the life of the server process. It is now fixed once, where every cursor is opened, plus two places in the explode cursor that no close could reach; this needs a review pass.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/TableValue.cs, src/engine/DAE/Runtime.Data/ExplodeTable.cs, src/engine/DAE/Runtime.Data/LocalTable.cs, src/engine/DAE/Runtime.Data/ProjectTable.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Data/UnionTable.cs, src/engine/DAE/Runtime.Data/AdornTable.cs, src/engine/DAE/Runtime.Data/ExtendTable.cs, src/engine/DAE/Runtime.Data/QuotaTable.cs, src/engine/DAE/Runtime.Data/RestrictTables.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/CursorOpenFailure.d4, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/TableOpenFailureTest.cs, docs/migration-notes/extensions-engine/value-ownership.md, tools/docs-migration-notes/pages.tsv
----
## What was wrong

Every cursor the engine opens is a `Table` (`TableValue.cs`). `Table.Open` called the subclass's `InternalOpen` and only then set `_active`, and `Close` does nothing unless `_active` is set, so when `InternalOpen` threw part-way nothing it had taken was released - source cursors, rows, a union's or a sort's whole working buffer, and any stream-backed value in them, for the life of the process. A run-time error while a union fills its buffer, a duplicate refused by a sort over a key tagged `DAE.Enforced = "false"`, and `Program.CheckAborted()` throwing on a cancelled query each reach it.

## What changed

- **`Table.Open`** wraps `InternalOpen` in `try`/`catch`: on a throw it calls the new private `CloseAfterFailedOpen` and rethrows the original error unchanged. That method runs `InternalClose`; an error from the teardown is logged through `_program.ServerProcess.ServerSession.Server.LogError` when the cursor has a program (the log call itself is guarded) and dropped otherwise. `_active` stays false, so the `Dispose` the plan node then makes does not tear down a second time. The contract is written in XML doc comments on `InternalOpen` and `InternalClose`: `InternalClose` must tolerate a partly-open cursor (test each field, null it after), `InternalOpen` need not clean up after itself.
- **Guards** for the new caller: `LocalTable.InternalClose` (`_scan`) and `ExplodeTable.InternalClose` (`_sourceTables`).
- **`ExplodeTable.PushSourceTable`** now releases what it took and no stack holds. Root branch: the root cursor is held in a local until it is on `_sourceTables`; a throw from `IsEmpty()` (or the push) disposes it. Child branch: the parent row and the child cursor are each handed off (local set to null) as their stack takes them, and a `finally` disposes whatever was not handed off - the empty-child case and every failure (`Program.Stack.Push`, `Execute`, `IsEmpty`, `_sourceTables.Push`). One small behaviour change: `_rootTable` is now null when the root was empty, where it used to keep a reference to the disposed root; it is read only by `PopSourceTable`'s identity comparison, which gives the same answer either way.
- **`ProjectTableMap.InternalClose`** now drops `_map` (it never did, on any close).
- **Deleted** the local `catch { ...Dispose(); throw; }` handlers in `AdornTable`, `ExtendTable`, `QuotaTable`, `RestrictTable`, `UnionTable` and `SortTableBase.InternalOpen`. Three of them disposed a source without nulling it, so with the seam in place they would have disposed it twice. `SortTableBase`'s long comment describing the old fault is replaced by a one-line pointer to `Table.Open`.
- **Migration note** on `docs/migration-notes/extensions-engine/value-ownership.md` (`Look for` `InternalOpen`, `InternalClose`), and its `pages.tsv` line. `check_notes.py` and `check_size.py` both exit 0.

The teardown audit in the plan was checked against the tree, not redone: every `Table` subclass's `InternalClose` other than the two guarded above null-tests its fields; `MemoryScan` and `TableValueScan` inherit `TableScan`'s guarded close.

## Tests, and what each verifies

- **`CursorOpenFailure.d4`** (new coverage script, manifest entry `pass`, between `CursorLibrary` and `Cursors`). Five blocks over three `System.Temp` tables it creates and drops, each reading `StreamCount()` either side of one failed open and asserting the error was raised; a stream-backed `Binary` variable is carried into the rows with `add`, because a `Binary` stored in a memory-device column is not stream-backed and the count would not move (the header says so):
  - a union whose right side divides by zero after the left side is buffered - the seam (`UnionTable`);
  - an engine sort whose source divides by zero after two rows are buffered - the seam over `SortTableBase` now that its local handler is gone (confirmed by `ShowPlan`: an `OrderNode` with a static cursor over an ascending source, which `OrderNode.InternalExecute` runs as an `OrderTable`);
  - an explode whose child expression divides by zero while the first child cursor is tested for rows - the `PushSourceTable` child branch;
  - an explode whose root expression divides by zero while it is tested for rows - the root branch;
  - the control: the same union with a restriction that raises nothing holds streams while open (asserted) and gives them all back on close.
  The two explode blocks were added beyond the plan's three because the seam alone does not fix them (measured below).
- **`TableOpenFailureTest.AFailedOpenIsTornDownOnceAndKeepsItsOwnError`** (new, `tests/DAE.Server.Tests`, on `InProcessTestFixture`): a private `Table` subclass built with the value-manager constructor whose `InternalOpen` throws one exception and whose `InternalClose` counts and throws a second. Asserts `Open` throws the first (same instance), `InternalClose` ran once, `Active` is false, and `Dispose` afterwards does not call `InternalClose` again.

## Measured

- The new script against the engine built from HEAD (`d0798ff6`, `DAE.csproj` built in a scratch worktree, its assembly swapped into `artifacts/bin/DAE.Server.Tests/debug/` and restored afterwards, hashes checked): **fails**, *A union that failed to open left 1 stream(s) behind.* (An earlier three-iteration version of the block reported 3, matching the plan's measurement.)
- Against an engine with only the `Table.Open` change and none of the `ExplodeTable` change: **fails**, *An explode whose child expression failed left 2 stream(s) behind.* - so that block pins the `PushSourceTable` arm, not just the seam.
- Against this change: passes.
- By hand through `dataphor d4 run --in-process`, three failed opens each: explode child failure leaked 15 streams at HEAD, 6 with the seam only, 0 with the change; explode root failure leaked 3 at HEAD, 3 with the seam only, 0 with the change. (A test run stops at the script's first failing block, so the root block's HEAD failure is shown only by this measurement.)

## Targeted tests run (all pass, exit code 0)

`dotnet build Dataphor.slnx`, then `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=CursorOpenFailure|Name=Orders|Name=Sorts|Name=Explode|Name=TestProject|Name=TestAdornedConstraints|Name=Cursors|Name=CursorLibrary|Name=StreamValues|Name=Browse|FullyQualifiedName~TableOpenFailureTest|FullyQualifiedName~CursorTest|FullyQualifiedName~ContainerValueOwnershipTest"` - 19 tests, statement-change check 3,131 compared, 0 changed. `Browse` was added to the plan's list because it is in the same file as the sort change.

## For the reviewer: known gaps and judgement calls

- `Table.Open` is on the path of every query, so the review's wider ring is a judgement call: the coverage-script parts are the obvious candidates, since every script opens cursors.
- **The logging branch is not exercised by a test**: the C# case builds its table with no program, so it covers only the drop branch. A teardown that throws over the engine's own cursors should not happen after the audit; the log branch is there for extensions.
- **`ExplodeTable` child push, unreachable ordering case**: if `_parentRows.Push` threw after `_sourceTables.Push` succeeded, the stacks would be misaligned. Argued unreachable rather than guarded: both stacks share `MaxStackDepth` and `_parentRows` always holds one fewer item than `_sourceTables`, so the first push overflows first.
- **`ExplodeTable.NewParentRow`** still leaks its new row if `currentRow.CopyTo(row)` throws. Not one of the ticket's arms and not measured; noted rather than changed.
- **No test for `ProjectTableMap`**: it is unreachable from D4 (nothing assigns `ProjectNodeBase.EqualitySorts`, per the `NOTE:` in `ValueManager.cs`), so the `_map` drop is a fix to a dormant path. No test for the `LocalTable` guard either (a null check).
- **Cancellation** (`CheckAborted` throwing in a populate loop) is covered by inspection only: it is an ordinary exception through the same `catch`.
- `DistinctTable` benefits from the seam too (its `_map` is now dropped on a failed populate), but it is also unreachable from D4.
