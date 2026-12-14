description: A table can be changed after it exists - its uniqueness rules switched on or off, a new one added, a sort order added. Several of those changes are accepted and then not acted on, and some of them leave the table unreadable from the next time the server starts, with its rows stranded in storage.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Compiling/CompilerException.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Tables.d4, tests/DAE.Server.Tests/CopiedKeyEnforcementTest.cs, docs/migration-notes/d4-language/keys.md, tools/docs-migration-notes/pages.tsv
difficulty: hard
repro: verified
----

## One omission, seven measured symptoms

Every symptom below is the same gap: **`alter table` and `alter view` rewrite the table's stored definition and never re-derive what that definition needs.** Two halves of "what it needs":

- **The derived flags.** A key carries tags the engine reads once, when the key is compiled, and then keeps as C# fields: `DAE.Enforced` becomes `Schema.Key.Enforced` and `DAE.IsSparse` becomes `Schema.Key.IsSparse` (`Compiler.CompileKeyDefinition`, `src/engine/DAE/Compiling/Compiler.cs:3220`). `AlterKeys` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:1180`) writes the tag and touches neither field, nor the key constraint the engine compiles from `Enforced`. So after such a statement the tag and what the engine does disagree, until the next server start reads the tag out of the stored definition and they swap over.
- **The dependency record.** A table's stored definition is replayed at the next server start in a loading context, where only the objects recorded as that table's dependencies are visible - the invariant is already written down in [docs/architecture/catalog-and-store.md](../../docs/architecture/catalog-and-store.md): *a stored definition is recompiled against its recorded dependencies alone*. `AlterTableNode.InternalExecute` (`DDLNodes.cs:1824`) re-emits the definition at the end (`UpdateCatalogObject`, which deletes and re-inserts the dependency rows from the live object) but nothing adds to the live object's dependency list, so the list stays as the `create` statement left it while the definition changes under it. A definition that now needs one more operator than the list holds cannot be compiled, and every statement naming the table fails for the life of the instance.

The second half has two causes, and both have to be handled:

- Where the alter **compiles** the new object, the attach call is already written and is simply thrown away. `Compiler.CompileKeyConstraint` ends with `plan.AttachDependencies(constraint.Dependencies); // Attach dependencies of the constraint to the table` (`Compiler.cs:4289`) and `CompileOrderColumnDefinitions` calls `plan.AttachDependency(column.Sort)` (`Compiler.cs:3690`). `Plan.AttachDependency` attaches to the plan's current *creation object* and does nothing at all when none is pushed (`src/engine/DAE/Compiling/Plan.cs:793`), and the alter nodes push none. `AlterTableNode.CreateColumns` (`DDLNodes.cs:1735`) is the one method in the family that solves this, with a stand-in object and `table.AddDependencies(dummy.Dependencies)`.
- Where the alter only **writes a tag**, nothing is compiled at all, so there is no attach call to rescue: the operators the definition needs change because the *meaning* of the definition changed. `DAE.IsClustered` is the case - which key a table's rows are physically kept in decides whether another key's constraint needs the ordering operator `iOrder`.

### The symptoms

All measured on 2026-12-14 at `3672b7ca`, through an in-process engine with no database server (`dataphor d4 run --in-process` over a copied library folder, two runs over one instance directory being the restart), on tables in the default in-memory device. "Unloadable" below means every statement naming the table fails, from the next server start onwards and for the life of the instance, with

```
Errors occurred while attempting to deserialize catalog object id (<id>).
  caused by: Unable to resolve operator reference "<name>" with signature "<signature>".
```

while the rows are still in the store and nothing can reach them.

| # | Statement, over `create table Q { A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = "false" } }` unless stated | What happens |
|---|---|---|
| 1 | `alter table Q { alter key { U } alter tags { alter DAE.Enforced = "true" } }` | accepted; **unloadable** (missing `iOrder`) |
| 2 | the same in reverse, over a table whose `key { U }` carries no tag: `alter tags { create DAE.Enforced = "false" }` | accepted and **ignored**: an insert sharing a `U` value is still refused in that server with *The table Q already has a row with U (30).*, and accepted from the next start on |
| 3 | `alter tags { alter DAE.Enforced = "yes" }` | accepted; the next `select Q order by { U }` fails with *Internal error: Unexpected exception encountered during compilation. caused by: String 'yes' was not recognized as a valid Boolean.*, and the table is **unloadable** with the same message |
| 4 | `alter key { U } alter tags { create DAE.IsSparse = "true" }`, over `{ A : Byte, U : Byte { nil }, key { A }, key { U } }` | accepted and **ignored** (a second row with a nil `U` is still refused in that server); **unloadable** after the restart (missing `iOrder`) |
| 5 | `alter table Q { alter key { U } alter tags { create DAE.IsClustered = "true" } }` | accepted; **unloadable** (missing `iOrder`). This one compiles nothing, so it is the arm an attach call cannot fix |
| 6 | `alter table Q { drop key { U } }` then `alter table Q { create key { U } }` - the drop-and-create route the fix ticket offered as the workaround | accepted; **unloadable** (missing `iOrder`). **The workaround does not work** |
| 7 | `alter table Q { create order { N sort CompareText(left.value, right.value) } }` over `{ A : Byte, N : String, key { A } }`, and the same clause in `alter view` over a view of that table | accepted; **unloadable** (missing `System.CompareText`) |

Arm 6 is why refusing the statement is not on its own an answer: there would then be no working way for an application to change whether a key is checked.

### The decisive measurement

The catalog store is plain SQLite, so what each statement recorded can be read directly (`<instance directory>/Catalog/DAECatalog.sqlite`, tables `DAEObjects` and `DAEObjectDependencies`). Against the **declared twin** - the same table written with `key { U }` enforced from the start, which loads correctly - the altered table's record is short by exactly the operators the new definition needs:

- arm 1 and arm 6: the altered table records 11 dependencies, the declared twin 12. The one missing is `System.iOrder0000000723`. The other ten are there because `key { A }` was enforced at create time and its constraint recorded them.
- arm 7: 12 against 13, missing `System.CompareText0000000774`; nothing else differs.

So the acceptance check for this work is a **set comparison against the declared equivalent**, not a list of operator names: an operator name is an artifact of which key happens to be clustered and of the column types.

### A hypothesis verified, and the trap in it

Pushing the table as the plan's creation object around the key and order work in `AlterTableNode.InternalExecute` was tried at `3672b7ca` (two lines, `DAE.csproj` built alone and its assembly copied over the layout's; reverted afterwards). It closes arms 6 and 7 - both tables load, and arm 7's dependency set becomes **exactly** the declared twin's 13.

It is also measurably too wide: arm 6's set came out at **18** against the declared twin's 12, with `System.Count`, `System.iAnd`, `System.iCompare`, a second `System.iEqual`, `System.iOr` and `System.iProject` added. Those come from `Compiler.CompileCatalogConstraintForKey` (`Compiler.cs:8682`), which `CreateKeys` compiles and executes to check the existing rows and then throws away: it builds `Count(T over { key columns }) = Count(T)`, and with the table pushed, every operator of that throwaway expression became a permanent dependency of the table. **The push has to be scoped to the compilation of what becomes part of the definition** - the key, its constraint, the order - and must not cover the row-validation compile or the `ValidateConstraint` helpers beside it.

## What done looks like

**`alter table` and `alter view` leave the table's flags, constraints and dependency record agreeing with the definition they wrote.** Concretely, after any such statement:

- each of the table's own keys has `Enforced` and `IsSparse` equal to what its tags now say, and has a key constraint exactly when `Enforced` says it should;
- switching a check **on** validates the rows first and is refused, naming the table and the key, where the rows break it - the behaviour `alter table ... create key` already has and which `Tables.d4` already characterizes;
- switching it **off** stops refusing duplicates in that same server, not only after a restart;
- the table records every dependency the equivalent declared table records, so the next server start can compile its stored definition.

A tag value that is not a boolean is refused by the statement that writes it, naming the tag and the value, rather than by whatever reads it next. `create table` refuses such a value today only by accident (arm 3's control: the same value in a `create table` statement fails with the same *Internal error: Unexpected exception encountered during compilation*, which is the compiler's catch-all), so this arm improves both statements.

### The mechanism to build

One re-derivation, run once per alter statement after the key, order and tag work and before `UpdateCatalogObject`, in both `AlterTableNode.InternalExecute` and `AlterViewNode.InternalExecute` (`DDLNodes.cs:1942`, which shares every helper and shows arm 7). It subsumes the per-site attach, because re-deriving covers arm 5, which an attach cannot:

1. Re-read `Enforced` and `IsSparse` for each of the table's own (non-inherited) keys from the key's own metadata, the way `Compiler.MakeCopiedKeysTheTablesOwn` (`Compiler.cs:3410`) already does for a copied key - its remarks say why the dependency half is the dangerous one and are worth reading first.
2. Where a key gains a constraint, validate the existing rows and compile the constraint; where it loses one, detach it. `AlterTableVarNode.CreateKeys` (`DDLNodes.cs:1190`) is the model for the first and already does both halves correctly except for the dependency recording.
3. Recompile the key constraints of the keys whose constraint is affected by a clustering change, so arm 5 records what it needs. `Compiler.CompileTableVarKeyConstraints` (`Compiler.cs:4081`) compiles a constraint only where `key.Constraint == null`, so clearing it first is what makes that call re-derive.
4. Add the resulting dependencies to the table, with the creation object pushed around the compilations named in step 2 and 3 and **not** around the row validation.

Two shapes for the dependency half, and the first is recommended:

- **Add only, never clear.** The table keeps the dependencies its create statement recorded and gains whatever the new definition needs. Simple, and it cannot lose a dependency the columns, types, defaults or row constraints need - none of which is recompiled here. The cost is stale extras: switching a check *off* leaves the operators its constraint needed recorded, so they cannot be dropped while the table exists. That is not a regression - `drop key` and `drop order` already leave exactly the same residue - but say so at the site as a `NOTE:`.
- **Clear and re-derive the whole set** by recompiling the emitted definition. Exact parity in both directions, and the only shape under which a test can assert set equality everywhere. It means compiling a whole `create table` statement against the live catalog in the middle of an alter, which is a much larger change with real risk; do not reach for it unless the add-only shape turns out not to close an arm.

With add-only, the test assertions divide: **exact equality** with the declared twin for arms 1, 5, 6 and 7, where nothing the alter does makes a recorded dependency unnecessary, and **superset** for arms 2 and 4.

### Scope notes

- **This does not depend on `decide-what-an-unchecked-uniqueness-rule-promises`** (in `tickets/blocked/`). That decision is about whether the engine may *rely* on an unchecked key's values being unique; this ticket is about the alter statement not acting on a change at all, which is wrong under either answer and needs the same state kept in step either way. If that decision lands as *trusted* while this is in flight, `Compiler.IsOrderUnique` (`Compiler.cs:3632`) goes back to reading `Schema.Key.Enforced` instead of the tag - which removes the "two readers of one fact disagree" arm of this defect rather than changing what has to be built.
- **The in-memory device's own trees need nothing here.** `NativeTable.AccessPaths` (`src/engine/DAE/Runtime.Data/NativeTable.cs:180`) reads `Schema.Key.Enforced` and `IsSparse`, and `NativeTable.Reconcile` (`:722`) already brings a live table's trees back into step - the memory device's alter arm calls it on all three of the statement's device passes, and the last of those runs after `AlterKeys`, so a flag changed here is seen. Check it rather than assume it, with a read of the table in the altered key's order in the same session.
- **Error codes are a compatibility surface, so add rather than renumber.** The invalid-value error needs a new `CompilerException.Codes` member; the highest in use is `105288`, so `105289` is free, with its `.resx` entry in `src/engine/DAE/Compiling/CompilerException.resx`. The two readers that throw today are `Compiler.GetEnforced` (`Compiler.cs:3177`) and `GetIsSparse` (`:3192`), both via `Convert.ToBoolean`; `DAE.IsClustered` is read with the same call in `FindClusteringKey` (`:3506`) and `FindClusteringOrder` (`:3790`), so the same helper serves all three.
- **Nothing here may change what a correct statement stores.** `Schema.Key.EmitStatement` writes a key's columns and its metadata and nothing else, so the flags reach the catalog only as tags; a re-derivation that wrote a tag back where none existed would change the D4 the catalog emits for every table. `MakeCopiedKeysTheTablesOwn`'s `DAE.IsSparse` handling shows the rule - write a tag only where the flag is true, remove it otherwise - and the review of `bug-a-copied-key-is-enforced-only-by-the-storage` checked the emitted script byte for byte afterwards. Do the same.
- **Rollback.** `CatalogDeviceSession` has the pieces: `AlterMetaData` (`src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs:2532`) is already logged, `SetTableVarColumnIsNilable` (`:3138`) is the pattern for an undoable flag change, `CreateTableVarConstraint`/`DropTableVarConstraint` for attaching and detaching a constraint, and `AddDependenciesInstruction`/`RemoveDependenciesInstruction` (`:314`, `:329`) for the dependency list - note that the first of those *clears* the whole list on undo and is only sound paired with the second, as `AlterOperator` (`:2598`) uses it. A rolled-back alter must leave the key's flags, its constraint and the dependency list as they were; `CatalogRollbackSnapshotTest` is where that is checked today and it compares no dependencies at all, so decide whether to widen it and say which way in the handoff.

## Tests

The project's rule buys a reproduction for a bug fix, at the lowest layer that shows it. These arms split across two layers because a coverage script cannot restart a server:

- **`tests/libraries/TestFramework.Coverage.Scripts/Documents/Tables.d4`** for everything visible inside one server: switching a check off and then inserting a row that shares the key's values; switching it on over rows that break it and being refused; a non-boolean value being refused by the alter statement. The file already carries an `alter key` block (`:114`) and an `alter table ... create key` block that checks the validate-then-refuse behaviour with a `try ... except` and a `raise` (`:133`), which is the idiom to match. `Tables` is already in `tests/DAE.Server.Tests/coverage-manifest.json` as passing, so no manifest change.
- **A C# fixture** for the restart arms and the dependency comparison, modelled closely on `tests/DAE.Server.Tests/CopiedKeyEnforcementTest.cs` - same fixture shape, `_instance.Server.Stop(); _instance.Server.Start();` as the restart, and its `AssertNoDependencyTheOtherLacks`/`DependencyNames` helpers, which ask `ObjectDependencies` in D4 and so name the gap instead of the symptom. Unlike that fixture's restart case, a regression here surfaces as a catchable error rather than a stack overflow, so these cases can assert on the failure as well as the success.

Cover each measured arm once, and no more: the seven rows above are seven behaviours, and the dependency comparison is the one assertion that covers the whole class rather than an instance of it. Do not add a case for a flag a type or the compiler already settles.

## Documentation

`docs/migration-notes/d4-language/keys.md` is the page (775 of its 4,000 words, re-measured 2026-12-14) and already carries two rows about `DAE.Enforced`, so this is a new row beside them rather than an edit of one. The `Look for` cell names what an application would literally contain: `DAE.Enforced`, `DAE.IsSparse`, `DAE.IsClustered`, `alter key`, `alter table`, `alter view`, `create key`, `create order`. Say plainly what changes for an application: a statement that was accepted and did nothing now does what it says and can be refused where the rows break the key, and a table that the next server start could not read can now be read. `tools/docs-migration-notes/pages.tsv` carries the entry's key, and `python tools/docs-migration-notes/check_notes.py` checks it. No architecture page needs new text - the invariant this restores is already stated in `docs/architecture/catalog-and-store.md`, which is at 1,487 of its 1,500 words and has no room for more.

## TODO

**Phase 1 - the re-derivation**

- Add a tag reader that refuses a value that is not a boolean, naming the tag and the value, with a new `CompilerException.Codes` member and its `.resx` entry; route `GetEnforced`, `GetIsSparse` and the two `DAE.IsClustered` reads through it.
- Re-derive `Enforced` and `IsSparse` for the table's own keys in `AlterKeys`, through a catalog-device-session method that logs an undo instruction for each flag it changes.
- Attach a key constraint where a key gains one, validating the existing rows first and refusing the statement naming the table and the key where they break it; detach it where a key loses one. Reuse `CreateKeys`' validation path rather than writing a second one.
- Clear and recompile the key constraints a clustering change affects, so arm 5 re-derives what its definition needs.
- Push the table as the plan's creation object around those compilations only - never around the row validation or `ValidateConstraint` - so that `CompileKeyConstraint`'s existing attach call lands on the table, and do the same for `CreateKeys` and `CreateOrders`.
- Make `AlterViewNode.InternalExecute` get the same treatment; it shares every helper and arm 7 was measured on a view as well as a table.
- Check that the emitted D4 for an unaltered table is byte for byte what it was (`Script('<table>')` before and after the change).

**Phase 2 - tests**

- Add the in-server arms to `Tables.d4`, in the existing `alter key` region, matching the `try ... except` / `raise` idiom already there.
- Add the fixture for the restart arms and the declared-twin dependency comparison; assert set equality for arms 1, 5, 6 and 7 and superset for arms 2 and 4, and say in each case's remarks which arm it pins.
- Confirm each new case fails at `3672b7ca` and passes after, and name in the handoff how that was shown.

**Phase 3 - documentation and checks**

- Add the row to `docs/migration-notes/d4-language/keys.md`, update `tools/docs-migration-notes/pages.tsv`, and run `python tools/docs-migration-notes/check_notes.py`.
- `dotnet build Dataphor.slnx`, then the targeted tests only: the new fixture by name and `--filter` for the coverage scripts over the areas this touches (`Tables`, `Orders`, `KeyAffectingUpdate`, `DeferredConstraintsWithKeys`, `JoinKeyInference`, and the catalog-rollback fixture). Name the filters used in the handoff; the wider run is review's.
- Record as a `NOTE:` at the site: the stale-extra dependencies the add-only shape leaves behind, and that `drop key`/`drop order` already leave the same residue; and whether `CatalogRollbackSnapshotTest` was widened to compare dependencies or deliberately not.
