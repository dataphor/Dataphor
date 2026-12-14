description: A table can be changed after it exists - its uniqueness rules switched on or off, a new one added, a sort order added. Several of those changes used to be accepted and then not acted on, and some left the table unreadable from the next time the server started. They are acted on now.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Compiling/CompilerException.cs, src/engine/DAE/Compiling/CompilerException.resx, tests/DAE.Server.Tests/AlteredKeyEnforcementTest.cs, tests/DAE.Server.Tests/CatalogRollbackSnapshotTest.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Tables.d4, docs/migration-notes/d4-language/keys.md, tools/docs-migration-notes/pages.tsv
difficulty: hard
repro: verified
----

## What was built

One re-derivation, `AlterTableVarNode.ReDeriveKeys` (`DDLNodes.cs:1285`), run once per `alter table` and once per `alter view` after the statement's key, order and tag work and before the device is asked to bring its own storage into step. It re-reads `DAE.Enforced` and `DAE.IsSparse` for each of the table's own (non-inherited) keys, puts `Schema.Key.Enforced` and `Schema.Key.IsSparse` back in step with them through a logged catalog-device-session method, attaches or detaches the key constraint accordingly, recompiles the constraint of a key whose sparseness changed or whose access path moved because the clustering key moved, and - with the table pushed as the plan's creation object around those compilations and nothing else - lets the attach calls that were already written in the compiler land on the table.

Three supporting pieces:

- **A checked reader for the three boolean tags.** `Compiler.GetBooleanTag` / `Compiler.ParseBooleanTag` (`Compiler.cs:3166`) replace `Convert.ToBoolean` in `GetEnforced`, `GetIsSparse`, `IsOrderUnique`, `FindClusteringKey` and `FindClusteringOrder`. A value that is neither `true` nor `false` is now refused with new error **105290**, *Tag "{0}" must carry "true" or "false", not "{1}"*, by the statement that writes it.
- **Scoped creation-object pushes.** `AlterTableVarNode.CompileKeyConstraint` (new, `DDLNodes.cs:1206`) wraps the key-constraint compile; `CreateOrders` wraps the order compile. The row check is deliberately *outside* the push - see "The trap, re-verified" below.
- **Rollback.** `CatalogDeviceSession.SetKeyFlags`, `SetKeyConstraint`, `DropKeyConstraint` (new, in the `#region Key` block) and `RecordAttachedDependencies` (new `#region Dependencies`). The last is the `RemoveDependenciesInstruction` + `AddDependenciesInstruction` pair `AlterOperator` already uses, driven from `SnapshotDependencies` / `RecordDependencyChange` in `DDLNodes.cs`, which bracket the whole of each `InternalExecute`. That also brings `CreateColumns`' pre-existing unlogged `table.AddDependencies(dummy.Dependencies)` under a rollback record for the first time.

## What to validate, and how it was measured

Everything below was measured on 2026-12-14 through an in-process engine with no database server - `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process --instance <n> --library-directory <a copy of the layout's Libraries> --instance-directory <a temp folder>`, two runs over one instance directory being the restart - on tables in the default in-memory device. The dependency sets were read straight out of `<instance>/Catalog/DAECatalog.sqlite` (`DAEObjects`, `DAEObjectDependencies`) and compared against a **declared twin**: the same table written with the altered definition from the start, which loads correctly.

| # | Statement | Before | After |
|---|---|---|---|
| 1 | `alter key { U } alter tags { alter DAE.Enforced = "true" }` | accepted; unloadable (missing `iOrder`); 11 dependencies against the twin's 12 | loads; **set equal** to the twin's |
| 2 | `alter key { U } alter tags { create DAE.Enforced = "false" }` | accepted and ignored - a duplicate still refused in that server | duplicate accepted at once; loads; **superset** (one stale `iOrder`, see the NOTE) |
| 3 | `alter tags { alter DAE.Enforced = "yes" }` | accepted; later *Internal error: Unexpected exception encountered during compilation*; unloadable | refused by the statement: *Tag "DAE.Enforced" must carry "true" or "false", not "yes"*. A `create table` carrying the same value is refused the same way, and so is a bad `DAE.IsClustered` |
| 4 | `alter key { U } alter tags { create DAE.IsSparse = "true" }` over a nilable `U` | accepted and ignored; unloadable | a second nil-`U` row accepted at once; loads; **set equal** to the twin's (better than the superset the fix ticket predicted) |
| 5 | `alter key { U } alter tags { create DAE.IsClustered = "true" }` | accepted; unloadable | loads; **set equal** to the twin's |
| 6 | `drop key { U }` then `create key { U }` | accepted; unloadable - the workaround did not work either | loads; **set equal** to the twin's |
| 7 | `create order { N sort CompareText(left.value, right.value) }`, on a table and on a view | accepted; unloadable (missing `System.CompareText`) | both load; **set equal** to each twin's |

Three further checks the ticket asked for:

- **The engine refuses, not the storage.** Switching a check on over two rows sharing a value is refused with *Violation of catalog constraint "General.Q.key { U }"* - the same shape `alter table ... create key` gives - and the key is left exactly as the statement found it (`Script` after a restart still shows `DAE.Enforced = "false"`).
- **The device is in step.** In the same session as the alter, with the rows still there: `ScriptData('Q order by { U }')` reads the table in the newly-policed key's own order, and a duplicate insert is refused with the *engine's* message, *The table Q already has a row with U (10).*, not the in-memory device's *Internal Index Error: "Duplicate key violation."*. `NativeTable.Reconcile` needed nothing: the re-derivation runs before the statement's last device pass, which is what puts it there.
- **The emitted D4 did not move.** `Script` over five tables and a view covering all three tags, a declared order and a writer-defined sort, captured under the HEAD engine assembly and under this one over the same instance: **byte for byte identical**. Nothing here writes a tag back.

## The trap, re-verified

Pushing the table around the whole of `CreateKeys` is measurably too wide, as the fix ticket said: with the push covering `CompileCatalogConstraintForKey(...).Validate(program)` as well, arm 6's dependency set came out at **18** against the twin's 12, the extra six being operators of the throwaway `Count(T over { key columns }) = Count(T)`. The push is therefore scoped to the constraint compile alone, and `CompileKeyConstraint`'s remarks carry that measurement.

## One thing the fix ticket did not foresee, and the reviewer should look hardest at

**The row check is blind while the key is part of the table.** `Count(T over { K }) = Count(T)` is the check `alter table ... create key` uses, and it is honest there only because its key is not yet part of the table: a projection onto the columns of a key the table variable *claims* is compiled as one result row per source row, whatever the storage holds. Measured over two rows sharing a value, with `key { U }` declared but unenforced: `Count(Q over { U })` answered **2**, so the check compared 2 with 2 and passed, and the first thing to notice the duplicates was the in-memory device rebuilding its trees - *Internal Index Error: "Duplicate key violation."*, naming nothing. A `group by { U } add { Count() C }` form is blind for the same reason (it answered two groups over two rows).

So `ValidateKeyOverExistingRows` (`DDLNodes.cs:1437`) **takes the key out of `tableVar.Keys` for the length of the check and puts it back at the same index in a `finally`**, which makes the check answer 1 against 2 and the statement refuse. That is the one place in this change that mutates a live catalog object without a logged instruction, deliberately - nothing else may see the removal, and the `finally` is what the rollback of it is. Two things to weigh:

- The window is brief and inside one statement, but it is a *live* catalog object: a concurrent session compiling against the same table during the check would see one fewer key.
- If the key being switched on is itself the clustering key, taking it out moves clustering for the duration, and the read could in principle be planned against an access path the device's trees do not serve. Not reproduced - every arm measured reads fine - but not proved impossible either. A clustering key *can* be unenforced today (`bug-a-clustering-key-may-be-one-two-rows-can-share` is the ticket for that), so the shape is reachable.

This is also where the blocked decision `decide-what-an-unchecked-uniqueness-rule-promises` touches the work after all: the compiler trusting a key it is not policing is exactly what makes the check blind. The ticket's claim that the fix does not *depend* on that decision still holds - what has to be re-derived is the same under either answer - but if that decision lands as "not trusted", this removal stops being necessary and should go.

## Known gaps

- **No SQL device was exercised.** `DATAPHOR_TEST_MSSQL` and `DATAPHOR_TEST_PGSQL` are unset on this machine, so every measurement is the in-memory device. The device half of an alter is unchanged by this work - the statement handed to the device still carries only the created and dropped keys and orders, so a `DAE.Enforced` flip adds no index DDL - which means that on a SQL device switching a check on now gives the engine a constraint while the database still has no unique index. That is the same state a declared `key ... tags { DAE.Enforced = "false" }` leaves, so it is not new, but it is unmeasured. CI runs the SQL Server passes against LocalDB.
- **A sparse-to-strict alter is a behaviour arm beyond the measured seven.** `narrowed` in `ReDeriveKeys` treats "the key keeps its constraint and stops ignoring nils" as a narrowing and checks the rows for it, which refuses an alter the old code accepted silently. It follows from the same rule and is covered by the stand-in key's sparseness, but no arm of the ticket measured it and no test pins it - the reviewer should decide whether it wants one.
- **`clusteringMoved` recompiles every enforced key's constraint when the clustering order moves**, not only the ones whose plan actually changes. Correct but wider than necessary; an `anyChange` guard was tried as an optimisation and was **wrong** - arm 5 moves clustering with no flag change at all and the guard silently un-fixed it. Worth knowing before anyone narrows this again.
- **`libraries/SQLDevice/Source/SQLDevice.cs:1503`** still reads `DAE.IsClustered` with `Convert.ToBoolean`. Unreachable with a bad value now, because `FindClusteringOrder` refuses it first, so it was left alone.
- **The engine (`plan.IsEngine`) path re-derives the flags and stops.** A repository engine compiles no key constraint at `create table` either (`Compiler.CompileCreateTableVarStatement`), so attaching one on an alter would be adding what its create statement does not. Untested - no fixture drives an alter through an engine.

## Tests

Each test below, with what it verifies. Every one was run against the HEAD engine assembly (built from `src/engine/DAE/DAE.csproj` in a worktree at `2be16849`, whose `src/` is identical to `3672b7ca`, and swapped over `artifacts/bin/DAE.Server.Tests/debug/`) and **failed there**, then passed against this tree.

`tests/DAE.Server.Tests/AlteredKeyEnforcementTest.cs` - new, six cases, modelled on `CopiedKeyEnforcementTest` and reusing its `AssertNoDependencyTheOtherLacks` / `DependencyNames` shape so a failure names the missing dependency rather than the symptom:

| Case | Arm | Assertion |
|---|---|---|
| `EnforcingAKeyRecordsWhatThatCosts` | 1 | dependency set **equal** to the twin's; loads after a restart |
| `UnenforcingAKeyTakesEffectAtOnce` | 2 | duplicate accepted in the same server; **superset**; loads |
| `MakingAKeySparseTakesEffectAtOnce` | 4 | second nil row accepted in the same server; **superset**; loads |
| `ClusteringAKeyRecordsWhatTheOtherKeysThenNeed` | 5 | **equal**; loads. The arm that compiles nothing of its own |
| `DroppingAKeyAndCreatingItAgainRecordsWhatItNeeds` | 6 | **equal**; loads. The workaround that did not work |
| `AddingAnOrderRecordsItsSort` | 7 | **equal** for the table and for the view; both load. Two code sites in one case |

All six failed at HEAD: four on the dependency comparison, two on the duplicate being refused.

`tests/libraries/TestFramework.Coverage.Scripts/Documents/Tables.d4` - three blocks added in the existing `alter key` region, matching its `try ... except` / `raise` idiom, for what is visible inside one server: a check switched off then back on (a duplicate accepted, then refused again); enforcing a key the rows already break being refused; `DAE.Enforced = "yes"` being refused. The script stops at its first failing block, so only the first is proved by the test run at HEAD - the other two were proved one CLI run each, both reporting *was ALLOWED* at HEAD and *refused* here. `Tables` is already a `pass` entry in `coverage-manifest.json`; no manifest change.

`tests/DAE.Server.Tests/CatalogRollbackSnapshotTest.cs` - **widened, deliberately**, which the ticket left as a decision. Its snapshot reached neither a key's derived flags, nor whether a constraint polices a key, nor a table's dependency record, so none of the three new undo instructions was checked by anything. Two dimensions added for table variables - `keys:` (each key's columns, inherited, enforced, sparse, and the name of its constraint) and `dependencies:` (the recorded dependency ids) - plus one case, `EnforceKey`, whose statement the engine acts on where the existing `AlterKey` case's `Frontend.Title` is one it only stores. Dependencies are table variables only on purpose: a scalar type's representations and specials load theirs from the store on first use, so a statement that merely read one would move the snapshot with nothing having changed. **The widening was proved to bite**: with `SetKeyFlagsInstruction` deliberately given the new values instead of the original ones, the `EnforceKey` case failed with `now: ... enforced=True` / `was: ... enforced=False`; the probe was reverted. All 101 cases pass.

No test was added for wiring, for a getter, or for anything the compiler already settles.

## Commands run

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AlteredKeyEnforcementTest|FullyQualifiedName~CopiedKeyEnforcementTest|FullyQualifiedName~CatalogRollbackSnapshotTest|FullyQualifiedName~ColumnChangeRollbackTest|Name=Tables|Name=Orders|Name=KeyAffectingUpdate|Name=DeferredConstraintsWithKeys|Name=JoinKeyInference"
python tools/docs-migration-notes/check_notes.py      # 357 entries on 35 pages, 0 errors
python tools/docs-size-check/check_size.py            # 65 files checked, 0 over the limit
```

120 passed, 0 failed, 0 skipped (1 m). `StatementChangeCheck: 0 statement(s) changed, 0 skipped, 3,795 compared` on the run that included the coverage scripts. `ForeignSuperKeysAndConstantReferences` is Skipped as its recorded `known-failure` (`test-pre-3-1-scripts-policy`) when it is in the filter; it was in the first run and not the last. No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

**Review runs one ring wider**: the other fixtures in `DAE.Server.Tests` that touch the catalog device session and the alter path, and the coverage scripts for the engine areas the diff touches. The diff reaches the lexer, parser and compiler only through `Compiler`'s tag readers, which every `create table` with one of these tags goes through - so the part commands are a judgement call, not plainly owed.

## Documentation

One row added to `docs/migration-notes/d4-language/keys.md`, beside the two that are already about `DAE.Enforced`, with `tools/docs-migration-notes/pages.tsv` keyed to it. The page measured 775 words before and 1,176 after, against its 4,000-word cap. `Look for` names `DAE.Enforced`, `DAE.IsSparse`, `DAE.IsClustered`, `Storage.Enforced`, `alter key`, `alter order`, `create order` - `alter table` and `alter view` were left off deliberately: the row above it already carries `alter table`, and a term that matches every application's D4 is not a search term. The row says plainly that a statement which was accepted and did nothing now does what it says and can be refused, that error 105290 is new, and - the thing the reviewer should check the wording of - that **a table already left unreadable by an earlier release is not repaired by upgrading** and has to be re-created from a backup or the application's own catalog script.

No architecture page needed new text: the invariant this restores is already in `docs/architecture/catalog-and-store.md`, which is at 1,487 of its 1,500 words. `ReDeriveKeys` cites that page rather than repeating it.

## Tripwires parked at their sites

- `DDLNodes.cs`, in `ReDeriveKeys`' remarks - `NOTE:` that dependencies are added and never cleared, so switching a check off leaves the operators its constraint needed recorded and they cannot be dropped while the table exists; that `drop key` and `drop order` already leave exactly the same residue; and what the alternative (recompiling the whole emitted definition mid-alter) would cost.

## What review should do

- Weigh the key removal in `ValidateKeyOverExistingRows` against the two hazards named above, and say whether the concurrency window and the clustering-key case are accepted tradeoffs, a tripwire, or work.
- Decide whether the sparse-to-strict narrowing arm owes a test.
- Check the migration-notes wording about a table that cannot be repaired by upgrading - it is advice a deployment will act on.
