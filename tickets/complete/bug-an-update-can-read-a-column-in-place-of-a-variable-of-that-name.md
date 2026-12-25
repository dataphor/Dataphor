description: When a variable that chooses rows shares its name with a column, an update could add a second copy of a row, an insert could be wrongly accepted or refused, and a browse could show no rows, usually with no error. The variable now keeps its meaning.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Symbols.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/JoinNodes.cs, libraries/SQLDevice/Source/SQLDevice.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/LookupSourceNames.d4, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, tests/DAE.Server.Tests/coverage-manifest.json, docs/modernization-plan/known-defects.md, docs/migration-notes/d4-values.md, docs/migration-notes/extensions-engine.md, docs/migrating-to-4.0.md, tools/docs-migration-notes/pages.tsv
repro: verified
severity: corruption
likelihood: unusual
----
# Compile a run-time lookup with the names the statement had

Some statements are finished while they run: the engine writes a table expression out as D4, adds a condition or a sort, and compiles the result. That second compile replays the names the statement had, and it used to add names the statement did not have, so a variable could be read as a column.

A *row context* is a stretch of the symbol stack in which the columns of a row-typed symbol can be named on their own.

## What changed

- `Symbols.CopyTo(Symbols target)` (new, public) copies the symbols a name can resolve to and starts the row context where it started. `Compiler.SnapshotSymbols`, `TableNode.PushSymbols` and `SQLDevice.Translate` use it.
- `Symbol.HidesColumns` (new) marks a row whose columns are reached only through its name. `TableNode.PushLookupRow(Plan)` (new, protected) pushes the row being looked up with that mark under a generated name. `CompileSelectNode` and the four `Ensure…Node` methods of `JoinNodes.cs` use it.
- `SQLDevice.Translate`, which compiles an operator the device has no map for a second time, had the same mistake: a wrong value from a row variable's column, and *Unknown identifier* for a column of an enclosing `foreach row`.
- Records: K87 in `known-defects.md`, entries in `d4-values.md` and `extensions-engine.md`, and a re-measured count in `migrating-to-4.0.md`.

## Tests

- Coverage script `LookupSourceNames`, 17 cases, each checking the rows left behind. Run singly on the engine without the change, 11 fail; the other six are the control and the cases that already worked.
- `ANameInAnUnmappedOperatorKeepsItsMeaning` in `DeviceTranslationGoldenTests`, two cases on each SQL device, no database needed. All four fail with the old loop.

## Review findings

The implement diff (`ticket(implement): bug-an-update-can-read-a-column-in-place-of-a-variable-of-that-name`) was read first, `JoinNodes.cs` and `TableNode.cs` without whitespace, then the code around it. No source file was changed by this review.

**Checked by reading**

- `CopyTo` takes its range and row base exactly as `ResolveVariableIdentifier` does, and copies the same symbols in the same order as the loops it replaces, so stack positions are unchanged. A row context with nothing in it is not copied, which changes nothing: the only reader of `Plan.InRowContext` was the loop that was removed.
- `PopWindow` clears the symbols and drops the frames, so the shorter `PopSymbols` leaves nothing behind, also after a failed compile. Its unused parameter stays because an extension can call the method.
- The mark survives the copies: snapshots copy whole symbols, so a lookup compiled inside another lookup sees the outer row hidden too, and generated names cannot collide.
- No other copy of the replay loop is left in `src/`, `libraries/`, `samples/` or `tests/`.
- The row a browse adds, `origin`, still has visible columns. That is safe, because emitted variable names are rooted (`.V`) and cannot match `origin.V`.
- Line endings and byte-order marks are kept. The migration notes and K87 agree with the code. No page under `docs/architecture/` describes this compile step, so none was out of date.

**Checked by running, beyond the script** (`dataphor d4 run --in-process`; all correct): a browse over a renamed column with the variable's name, reversing direction and searching; a union update inside two nested `foreach row` loops; and a union update inside an application transaction, beside a control. No tests were added, as they take the paths the script already pins.

**Found**

- Major, filed: `bug-a-quota-that-enforces-its-predicate-refuses-every-change` (backlog). `QuotaNode.EnsureValidateNode` is one more place that compiles while a statement runs, and it replays no names at all. It is broken before that matters: every insert or update through a `return … with { EnforcePredicate = 'true' }` fails on a wrong cast that dates from 2012. It is a ticket and not a fix here because the check also has to be decided for updates, where it counts the old row.
- Minor: none needed correcting.
- Tripwires: none recorded. `EnsureLeftExistsNode` is still untested, because its only user, `LeftExists`, has no caller; it is the same code as its tested sibling. `extensions-engine.md` is 14 words under its limit, which `check_size.py` already enforces.
- Tests: nothing was cut. The cases of the script are different statement shapes, and most would be silent if they broke.

**Run** (Debug unless stated, exit code 0 throughout). The name lookup is used by every script, so the coverage scripts were run whole, in five processes side by side with the rest:

- `dotnet build Dataphor.slnx` in Debug and Release: 0 errors. The Release build was not tested; CI does that.
- All 155 coverage scripts: 135 passed, 20 skipped by the manifest.
- 186 cases of the neighbouring fixtures: device translation on both devices, derived forms, application transactions, cursors, deferred reads, remote proposals, prepared and held plans, key enforcement, quota deletes and value ownership.
- `LiveDeviceTest` on SQL Server 2016 LocalDB and `LivePGSQLDeviceTest` on PostgreSQL 16: 67 passed, and the two corpus roll-ups, which always report as skipped. The implement stage had not run PostgreSQL.
- `ParserRoundTripCorpusTest` and `MetadataTagNameTest`: 676 passed, 19 skipped. The implement stage had not run these over the new script.
- `check_notes.py`, `check_size.py`, `check_links.py` with the workflow's options, and `check_paths.py`: no findings.

Not run: the UI tests. The change touches no client code.
