description: When a variable that chooses rows shares its name with a column, an update can add a second copy of a row, an insert can be wrongly accepted or refused, and a browse can show no rows, usually with no error.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Symbols.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/, tests/DAE.Server.Tests/coverage-manifest.json, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-values.md, tools/docs-migration-notes/pages.tsv
repro: verified
severity: corruption
likelihood: unusual
----
# Compile a run-time lookup with the names the statement had

Some statements are finished while they run. The engine writes a table expression out as D4 again (`EmitStatement`), adds a condition or a sort, and compiles the result. There are three such places:

- `TableNode.CompileSelectNode`, which looks up the row an update or a concurrency check works on;
- the four methods `EnsureLeftExistsNode`, `EnsureRightExistsNode`, `EnsureLeftSelectNode` and `EnsureRightSelectNode` in `JoinNodes.cs`, which look up the other side of a join, `having` or `without`;
- `CompileNode` in `OrderNodes.cs`, which builds the query behind a `browse`.

All three replay the caller's symbols, saved in `_symbols`, through `TableNode.PushSymbols`. The second compile then sees names the statement did not, and a variable is read as a column.

## Cause

A *row context* is a stretch of the symbol stack in which the columns of a row-typed symbol can be named on their own. `Symbols.ResolveVariableIdentifier` implements it, and it runs twice: once when the text is compiled and again in the binding walk. A correction has to hold for both.

1. `PushSymbols` puts **all** the caller's symbols in a row context, so the columns of every row variable become names. `Compiler.SnapshotSymbols` does not record where the original row context began. This affects all three places.
2. The row being looked up (`ASelectRow`, or `new` in the joins) is pushed in a row context above the caller's symbols, so its columns are found first. This affects the first two places.
3. The name `ASelectRow` can also be the name of a variable or a column.

The `origin.` row a browse adds is not a fourth cause. Emitted variable names are rooted (`.V`), and a rooted name does not match `origin.V`. A browse over a column named like the variable was tried and is right.

## Measured 2026-12-25

`dataphor d4 run --in-process`, Debug, no device. `T { I, K }`, `U { I, X }` holding `(1,5) (2,50) (4,5)`. Every case was run beside a control that differs only in the name, or in the row variable not being declared. "Prototype" is the change described below.

| Case | Before | Prototype |
|---|---|---|
| the four statements in the table of the fix-stage ticket (union with a renamed column, union with a row variable, projection, variable named `ASelectRow`) | wrong, as reported | as the control |
| `T` with a column named `ASelectRow`; an update through `rename`, then through a union of two renames | *A nil was encountered where a value was expected* | as the control |
| `var K := 2; insert row { 4 I, 10 K } into (T having (U where X >= K) with { EnforcePredicate = 'true' })` | refused: *New row violates having predicate* | inserted |
| the same with `var L := 2; var LRow : row { L : Integer } := row { 99 L }` and `X >= L` | refused, same message | inserted |
| `var K := 20; insert row { 2 I, 99 K } into (T without (U where X >= K) with { EnforcePredicate = 'true' })` (row 2 deleted first) | **inserted** | refused: *New row violates without predicate* |
| `System.Change(cursor, old, new, 'I')` over `T left lookup (U where X >= K)`, `var K := 60`, moving to `I = 2` | `X` is 50 | `X` is nil |
| the same with `L`, a variable of 20, and `LRow` holding `99 L` | `X` is nil | `X` is 50 |
| `var L := 2; var LRow := row { 99 L }`; walk `cursor((T where I >= L) browse by { K, I } capabilities { navigable, backwardsnavigable, bookmarkable, searchable })` | **no rows, no error** | rows 2, 3 |
| `foreach row in (U where X = 50) rename { I V } do update (((T where I >= V) rename { K V }) union ((T where I >= V) rename { K V })) where I = 2 set { V := 77 }`, key `{ I }` | refused: *another row already has the same values for key* | `(2,10)` becomes `(2,77)` |

The browse needs only a row variable in scope with a column named like the variable. No update is involved, so this is a wrong answer to an ordinary read.

The body of a `foreach row in` is a row context of its own: the loop row's columns are names there. Two updates inside such a loop (one with a further row variable declared in the body) work today and still work with the prototype. **Dropping the row context from `PushSymbols` altogether would break them**, which is why the snapshot has to record it.

## Design

Built as a prototype outside the tree and measured above.

- **`Symbols.CopyTo(Symbols target)`** (new, internal) copies the accessible symbols bottom to top and calls `target.PushFrame(true)` on reaching the row base. Range and row base are computed as `ResolveVariableIdentifier` computes them: from 0 with `_windows.FrameRowBase` while `AllowExtraWindowAccess` is on, otherwise from `Base` with the current window's `FrameRowBase`. The symbols are copied whole, so their flags survive.
- **`Compiler.SnapshotSymbols`** uses `CopyTo`, so the snapshot carries its own row context.
- **`TableNode.PushSymbols`** becomes `PushWindow(0)`, `PushFrame()`, `symbols.CopyTo(plan.Symbols)`. The plain frame is there because `Stack.FrameCount` fails on a window with no frame. **`PopSymbols`** becomes `PopWindow()`, which already discards the frames and symbols. Keep both signatures: they are protected members an extension's node could call.
- **A flag on `Symbol`** (for example `FHidesColumns`, set through an internal factory, copied by the copy constructor, false in the others) says that the columns of a row-typed symbol are reached only through its name. `ResolveVariableIdentifier` skips its column search for such a symbol. Leaving the looked-up row out of a row context is not enough: a snapshot that has one, as in the `foreach` case, extends over everything pushed after it.
- **`TableNode.PushLookupRow(Plan)`** (new, protected or internal) pushes the looked-up row with that flag under `Schema.Object.GetUniqueName()` and returns the name. `CompileSelectNode` and the four join methods use it, and pass the name to the condition they build. The row stays at offset 0, where the run-time stack has it.

The name must be a valid D4 identifier, because `SQLDevice.Translate` can write an expression out and parse it again. `GetUniqueName` gives `Object_` and a GUID, which is one. The name does not reach the generated SQL: parameters are named `P1`, `P2` and so on, and the device translation goldens passed unchanged. A reserved word such as `new` was considered and rejected, because a column of an adopted database table can be called that.

With the flag, the `EnterRowContext`/`ExitRowContext` pair around the pushed row in those five methods does nothing useful and can go. The prototype left it in.

## Tests run against the prototype

By swapping the engine assembly into a copy of the test binaries, all passing (exit code 0):

- scripts `Browse`, `Cursors`, `ScanTable`, `Exists`, `TableCallsWithStackReferences`, `AggregateSourceNames`, `CursorLibrary`, `EventHandlers`, `ApplicationTransactions`, `SemiTables`, `DML`, `DetailLookupTest`, `RowInsert`, `Orders`, `TestNetworkApplicationTransactions`, `JoinKeyInference`, `SessionTables`, `Explode`, `References`, `LanguageConstructs`;
- everything matching `Name~Update|Name~View|Name~Union|Name~Transition|Name~Proposable|Name~Foreach|Name~Modif|Name~Outer` (60 passed, 17 skipped);
- fixtures `DeviceTranslationGoldenTests`, `RemoteProposalStalenessTest`, `TypeChangeSummaryTest`, `RemoteValidateTest`.

Not run: a live database server, a Release build, and the UI tests.

## Related

`bug-a-running-operator-reads-the-callers-session-table` (backlog) concerns the same three places but which *tables* the text can see. It is separate work; leave it alone here.

## TODO

- Make the change above in `Symbols.cs`, `Compiler.cs`, `TableNode.cs` and `JoinNodes.cs`. Keep the `#if USENAMEDROWVARIABLES` branches, line endings and byte-order marks as they are. Document the flag as `IsBorrowed` is documented.
- Add one coverage script (for example `LookupSourceNames.d4`, in the style of `AggregateSourceNames.d4`) with a `pass` entry in `coverage-manifest.json`, in ordinal order. It should hold a case for each row of the table above, with one control, and the plain `foreach` update that works today. Check the table's rows after each update, because the worst failure raises nothing.
- Confirm the script fails on the engine without the change.
- Add K87 to `docs/modernization-plan/known-defects.md` (check that the number is still free).
- Add a migration note to `docs/migration-notes/d4-values.md` (3,527 words on 2026-12-25, limit 4,000) and its line in `tools/docs-migration-notes/pages.tsv`. An application can notice the browse, the insert through `having` or `without`, the lookup and the update.
- Build `Dataphor.slnx`. Run the new script and the filters above, split into two or three runs side by side. Then run `check_notes.py`, `check_size.py`, `check_links.py` and `check_paths.py`.
- By hand, if LocalDB is available: the union update and the browse over a table on a SQL Server device.
