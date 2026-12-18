description: When opening a cursor failed part-way, whatever it had already set aside was never handed back for the life of the server process. It is now fixed once, where every cursor is opened, plus two places in the explode cursor that no close could reach.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/TableValue.cs, src/engine/DAE/Runtime.Data/ExplodeTable.cs, src/engine/DAE/Runtime.Data/LocalTable.cs, src/engine/DAE/Runtime.Data/ProjectTable.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Data/UnionTable.cs, src/engine/DAE/Runtime.Data/AdornTable.cs, src/engine/DAE/Runtime.Data/ExtendTable.cs, src/engine/DAE/Runtime.Data/QuotaTable.cs, src/engine/DAE/Runtime.Data/RestrictTables.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/CursorOpenFailure.d4, tests/DAE.Server.Tests/coverage-manifest.json, tests/DAE.Server.Tests/TableOpenFailureTest.cs, docs/migration-notes/extensions-engine/value-ownership.md, tools/docs-migration-notes/pages.tsv
----
## What was done

Every cursor the engine opens is a `Table` (`TableValue.cs`). `Table.Open` used to set `_active` only after the subclass's `InternalOpen` returned, and `Close` does nothing for an inactive cursor, so when `InternalOpen` threw part-way nothing it had taken (source cursors, rows, a union's or sort's working buffer, and any stream-backed value in them) was released for the life of the process.

The implement stage (`ticket(implement): debt-a-cursor-that-fails-to-open-releases-nothing`):

- `Table.Open` catches a throw from `InternalOpen`, runs `InternalClose` through the private `CloseAfterFailedOpen` (an error from the teardown is logged to the server log when the cursor has a program, otherwise dropped) and rethrows the original error. The cursor stays inactive, so the caller's `Dispose` does not tear down twice. The contract is in XML doc comments on `InternalOpen` and `InternalClose`.
- Null guards in `LocalTable.InternalClose` and `ExplodeTable.InternalClose`; `ProjectTableMap.InternalClose` now drops `_map`.
- `ExplodeTable.PushSourceTable` releases the root cursor, child cursor and parent row it holds in locals when they are empty or when anything in between throws.
- The per-class `catch { Dispose(); throw; }` handlers in `AdornTable`, `ExtendTable`, `QuotaTable`, `RestrictTable`, `UnionTable` and `SortTableBase` are deleted (three would have disposed a source twice under the new seam).
- Migration note on `docs/migration-notes/extensions-engine/value-ownership.md` (`Look for` `InternalOpen`, `InternalClose`).
- Tests: the coverage script `CursorOpenFailure.d4` (five blocks: union, sort, explode child, explode root, and a control, each measuring `StreamCount()` around one failed open; manifest entry `pass`) and `TableOpenFailureTest` (teardown runs once, the open's error survives a failing teardown, the cursor stays inactive, `Dispose` does not tear down again). The implementer measured the script failing against the pre-change engine and the explode-child block failing against an engine with only the seam.

The review added two `NOTE:` tripwires in `ExplodeTable.cs` and changed nothing else.

## Review findings

**Read first:** the implement diff, then every `Table` subclass's `InternalOpen`/`InternalClose` in the tree (`src/engine/DAE/Runtime.Data/*`, `MemoryScan`/`TableScan`/`TableValueScan`, `CatalogDeviceTable`, `SQLTable` in `libraries/SQLDevice`, `OnTable` in `SystemTableValues.cs`), the new test and script, the migration note.

**Correctness of the seam - checked, no defect.** The teardown audit the handoff summarized was redone rather than trusted, because the whole fix depends on it: every `InternalClose` now reached over a partly-open cursor null-tests what it releases, or releases something that cannot be null. Two that looked unguarded are safe: `DistinctTable.InternalClose` calls `_enumerator.Dispose()` unguarded, but `_enumerator` is a `Dictionary<,>.Enumerator` struct whose default `Dispose` is a no-op, so the handoff's claim that `DistinctTable`'s `_map` is now dropped on a failed populate holds; `BrowseTable.InternalClose` clears a list created in the constructor. Subclasses that call `base.InternalOpen()` first (`DifferenceTable` pair, `JoinTables`, the three `RestrictTables` subclasses) release their own fields with guards and then call the base close. Nothing else calls `InternalOpen` directly: the default `InternalReset` goes through `Close`/`Open`. `RowTreeScan` and `ServerCursor` have similarly named methods but are not `Table`s and are out of scope.

**Side effect worth knowing (improvement, not a defect):** the seam also fixes a leak in the device cursors. `CatalogDeviceTable` (store connection, command, cursor) and `SQLTable` (the device cursor) used to keep what they had opened when their first `Next()` threw inside `InternalOpen`; their guarded `InternalClose` now releases it. The SQL device ones are covered by the live-device fixtures in CI only, where a database server is configured.

**`ExplodeTable.PushSourceTable` - checked, correct.** Traced every throw point: `Program.Stack.Push` (nothing pushed, so no pop; the parent row is disposed), `Execute`, `IsEmpty`, both stack pushes, and the empty-child path. Each releases exactly what no stack took. The `_rootTable` now being null for an empty root does not change `PopSourceTable`'s identity comparison.

**Tripwires parked (conditional, not tickets):**
- `ExplodeTable.PushSourceTable`: a throw from `_parentRows.Push` after `_sourceTables.Push` succeeded would misalign the two stacks. Unreachable today (shared `MaxStackDepth`, and `_parentRows` always holds one fewer). Parked as a `NOTE:` at the push; the handoff had it only in prose.
- `ExplodeTable.NewParentRow`: a throw from `CopyTo` would leak the new row. Copying between rows of one type raises nothing today. Parked as a `NOTE:` at the call.

**Error handling - checked.** The open's error reaches the caller unchanged, including when the teardown throws (pinned by `TableOpenFailureTest`). The logging branch has no test (the C# case builds its table with no program); accepted as stated in the handoff, since none of the engine's own teardowns throw over a partly-open cursor after the audit.

**Tests - kept both, added none.** `CursorOpenFailure.d4` pins the D4-visible behaviour for each class whose local handler was removed and for both explode arms, with a control that proves the instrument sees streams; that is the characterization test the project rules require. `TableOpenFailureTest` pins the handler's branching (one teardown, original error kept, inactive afterwards), which no D4 script can reach, and does not mock anything the repository owns. No test was added for the two tripwires because both paths are unreachable.

**Docs - checked.** The migration note is accurate after the audit and both doc gates pass (`check_notes.py`, `check_size.py`, exit 0). No architecture page describes `Table.Open`'s teardown (`grep -rl "InternalOpen\|Table\.Open" docs` finds only migration notes), so no architecture text was owed.

**Source hygiene - checked.** The edited files keep their CRLF and byte-order-mark state (`ExplodeTable.cs` checked after the review's edit). Comments state constraints rather than narrate. The `SortTableBase` comment about the old fault is replaced by a one-line pointer. No size concerns: the largest touched file is `OrderTables.cs`, and the change made it shorter.

**Performance - checked.** The `try`/`catch` in `Table.Open` costs nothing on the success path.

**Out of scope, unchanged:** the `#else` branch of `QuotaTable.InternalOpen` still assigns the misspelled `FSourceCount`; that is pre-existing dead code under `NILPROPOGATION`, which is defined.

## Tests run in review (all exit 0)

`dotnet build Dataphor.slnx` (0 errors), then:

- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~TableOpenFailureTest|FullyQualifiedName~CursorTest|FullyQualifiedName~ContainerValueOwnershipTest|FullyQualifiedName~OperandOwnership|FullyQualifiedName~RemoteValidateTest"`: 13 passed. These are the C# fixtures over cursor opening and value ownership, and the client-stack cursor path.
- Both coverage-script part commands from `AGENTS.md`: `[A-Ra-r]` 77 passed and 11 skipped in 3 m 55 s; `[^A-Ra-r]` 52 passed and 9 skipped in 3 m 31 s; the statement-change check passed in each. Why all of them: `Table.Open` is on the path of every query, and every coverage script opens cursors, so the whole coverage corpus is the set where a regression would show. That makes it the neighbouring ring for this change, not a full-suite run. The other fixture parts were left to CI.
