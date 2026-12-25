description: When a variable that chooses rows shares its name with a column, an update could add a second copy of a row, an insert could be wrongly accepted or refused, and a browse could show no rows, usually with no error. That is corrected; this is the review of the change.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Symbols.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/LookupSourceNames.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/coverage-manifest.json, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-values.md, docs/migration-notes/extensions-engine.md, docs/migrating-to-4.0.md, tools/docs-migration-notes/pages.tsv
repro: verified
severity: corruption
likelihood: unusual
----
# Review: compile a run-time lookup with the names the statement had

Some statements are finished while they run: the engine writes a table expression out as D4, adds a condition or a sort, and compiles the result. That second compile replays the names the statement had. It used to add names the statement did not have, so a variable could be read as a column.

A *row context* is a stretch of the symbol stack in which the columns of a row-typed symbol can be named on their own.

## What changed

- `Symbols.CopyTo(Symbols target)` (new, public) copies the symbols a name can resolve to and starts the row context where it started here. `Compiler.SnapshotSymbols` and `TableNode.PushSymbols` use it. Before, `PushSymbols` put every symbol in a row context. `PopSymbols` now only pops the window, which discards the frames and symbols.
- `Symbol.HidesColumns` (new) marks a row whose columns are reached only through its name. `ResolveVariableIdentifier` skips the column search for it.
- `TableNode.PushLookupRow(Plan)` (new, protected) pushes the row being looked up with that mark, under a generated name, and returns the name. `CompileSelectNode` and the four `Ensure…Node` methods of `JoinNodes.cs` use it in place of `ASelectRow` and `new`. The row context they entered around that row is gone, so their bodies are one level less indented: **read those two files with `git diff -w`**.

## A fourth place, not in the original ticket

`SQLDevice.Translate` has its own copy of the replay loop. When a SQL device has no map for an operator whose operands come from outside the query, the engine evaluates the operator and sends the result as a parameter. The device compiles the operator again from its text to do that. Two things were wrong, both seen on SQL Server 2016 LocalDB inside a `foreach row` body, over `Count(T where I >= NoMap(X))`:

- with `X` a variable of 2 and a row variable that has a column `X` of 99, it answered 0 instead of 2;
- with `X` a column of the loop row, it failed with *Unknown identifier ".UI"*. The loop asked only the current window whether it was in a row context, and an aggregate's source is walked in a window of its own.

The loop is now one call to `CopyTo`, which is why that method is public: the device is a separate assembly.

## Tests added

- Coverage script `LookupSourceNames` (`pass` in the manifest): one case for each row of the original ticket's table, a control, a right lookup, and the updates in a `foreach row` body that worked already and have to go on working. Each case checks the rows left behind. Run one at a time on the engine without the change, 11 of its 17 cases fail as the ticket recorded; the other six are the control and the cases that worked already.
- `ANameInAnUnmappedOperatorKeepsItsMeaning` in `DeviceTranslationGoldenTests`, two cases on each of the two devices, no database needed. With the old loop put back in `SQLDevice.cs` all four fail: *The operand is 99*, and *Unknown identifier ".LoopID"*. The operator raises its operand as an error, because the recording connection keeps a parameter's type and not its value.

## What was run (Debug, all passing, exit code 0)

- `Name=` LookupSourceNames, AggregateSourceNames, Browse, Cursors, ScanTable, Exists, TableCallsWithStackReferences, CursorLibrary, EventHandlers, ApplicationTransactions, SemiTables: 11 passed.
- `Name=` DML, DetailLookupTest, RowInsert, Orders, TestNetworkApplicationTransactions, JoinKeyInference, SessionTables, Explode, References, LanguageConstructs; `Name~` Transition, Proposable, Foreach, Modif, Outer; `FullyQualifiedName~` DeviceTranslationGoldenTests, RemoteProposalStalenessTest, TypeChangeSummaryTest, RemoteValidateTest: 65 passed, 7 skipped. No golden file changed.
- `Name~` Update, View, Union: 39 passed, 10 skipped.
- `LiveDeviceTest` on SQL Server 2016 LocalDB: 29 passed, and the corpus roll-up, which always reports as skipped.
- By hand on the same LocalDB, old engine beside new: the two union updates left both `(2,10)` and `(2,77)` before and only `(2,77)` now; the browse beside a row variable showed no rows before and rows 2 and 3 now.
- `check_notes.py`, `check_size.py`, `check_links.py` with the workflow's options, and `check_paths.py`: no findings, apart from `check_paths.py` not being able to read the implement ticket, which is deleted but still tracked until the commit. It scans tracked files only, so the new coverage script and this ticket were searched for paths by hand.

## Not run, and worth a look

- A Release build, the UI tests, and a live PostgreSQL server. The `SQLDevice` change is shared code, and the offline test covers the PostgreSQL device.
- The two join methods that check whether a row exists on the *left* (`EnsureLeftExistsNode`) have no caller that a script reaches: `LeftExists` is not called anywhere in `src/engine/DAE/Runtime.Instructions`. The method got the same change and no test.
- An extension's own table node that calls `PushSymbols` and relied on naming the columns of a caller's row variable would stop compiling its text. The migration note on `extensions-engine.md` says so. That page is now at 3,986 of its 4,000 words, so the next entry there needs a split first.
- `docs/migrating-to-4.0.md` lists the pages with a `nothing literal` search cell. It was re-measured (37 hits on 19 pages); it had also missed an earlier entry on `extensions-platform.md`.

`bug-a-running-operator-reads-the-callers-session-table` (backlog) concerns the same compile step but which *tables* the text can see. It was left alone.
