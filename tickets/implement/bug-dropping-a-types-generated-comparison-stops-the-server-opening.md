description: Dropping the comparison or equality operator that was generated for an application's own type, which is how one replaces it, leaves the server unable to start again, and leaves lists already in use sorted by the old comparison.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Schema/ScalarType.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, tests/DAE.Server.Tests/GrantInOperatorReloadTest.cs, tests/DAE.Server.Tests/CatalogRollbackSnapshotTest.cs, docs/migration-notes/d4-language/comparing-and-ordering-values.md
difficulty: hard
repro: verified
severity: corruption
likelihood: unusual
----
# Dropping a type's generated comparison stops the server opening

## Terms

`create type` makes several operators for the new type. This ticket calls them *generated operators*. Each has a *generator*, the schema object it was made for (`Schema.Object.Generator`, stored as `DAE.GeneratorID`):

| Generated operator | Generator | Where the generator remembers it |
|---|---|---|
| equality `iEqual`, comparison `iCompare`, `IsSpecial` | the type | `ScalarType.EqualityOperator`, `ComparisonOperator`, `IsSpecialOperator` |
| selector | the representation | `Representation.Selector` |
| read and write accessors | the property | `Property.ReadAccessor`, `WriteAccessor` |
| selector and comparer of a special value | the special | `Special.Selector`, `Comparer` |

## Cause, traced

There is one root cause: `Plan.AttachDependency` records a dependency on a generated operator as a dependency on its generator. So when `DropOperatorNode` asks who depends on the operator (`DropGeneratedSorts`, `CheckNoDependents`), the answer is nobody, and the drop goes ahead whatever still uses it. Three things are left behind.

1. **The generator's reference.** Its stored definition still carries the operator's number. On the next start `ServerCatalogDeviceSession.LoadCatalogObject` calls `ScalarType.ResolveGeneratedDependents`, which calls `ResolveCatalogObject(<number>)`, and `ComputeLoadOrder` finds no row and throws 113239. A `like` type of a system type is loaded at startup through its implicit conversion, so the server does not open. Any other type fails at its first use instead.
2. **The type's generated sort.** The engine makes `<Type>UniqueSort` (`left ?= right`) the first time a type is ordered or used in a key, and `<Type>EqualitySort` (`left = right`) for list searches. Either one goes on running the dropped operator until the server restarts, and is then recompiled against whatever resolves. Fixing only the first item would therefore make lists change order after a restart.
3. **The generated device maps.** A type mapped into a SQL device gets a generated map for its equality and comparison. The map of a dropped operator stays in the catalog and names something that no longer resolves. After that the type can be neither unmapped nor dropped: *Errors occurred while attempting to deserialize catalog object id (…)*.

## Measured

Measured 2026-12-25 with `dataphor d4 run --in-process` on the SQLite store, each case on a fresh instance directory, with a second process as the restart. "Now" is the tree at `fd973f82`. "Prototype" is a patched copy of `src/engine/DAE`, built outside the repository and not kept; its design is the one below.

| Case | Now | Prototype |
|---|---|---|
| drop `iCompare`, `iEqual` or `IsSpecial` of `create type OwnCmp like Integer` | does not open (113239) | opens |
| the same on a two-property type `Pt` | opens; first use of `Pt` fails with 113239 | works |
| drop a selector, an accessor, or a special's selector or comparer | first use of the type fails with 113239, or the server does not open | refused |
| order a table by `OwnCmp`, replace `iCompare` with a reversed one, order again | still the old order | the new order, before and after a restart |
| search a list, replace `iEqual`, search again, restart, search | not tried | the new equality each time |
| drop `iCompare` inside a transaction, then roll back | not tried | operator, sort, reference and device map are all back, also after a restart |
| drop `iCompare` while a table has a key of `OwnCmp` | succeeds | refused, naming the sort and the table |
| drop `iCompare` of a type mapped in a SQL Server device, then unmap and drop the type | the map is left behind; the unmap then fails | both succeed |
| `drop type` where a table, or a type `like` it, depends on it | succeeds and drops them too | the same |
| `alter type … drop special`, `alter special`, `drop representation`, `create special` | work | the same |

## Design

### Two kinds of drop

`DropOperatorNode` runs for a statement somebody wrote and also for the engine's own work: the `alter type` paths in `AlterScalarTypeNode`, and the drop script `DropGeneratedDependents` compiles for `drop type`. In the second kind the owner is going, or is about to be updated, so the new refusals must not apply. Give the node a flag for it. Set it at every `new DropOperatorNode(...)` in `AlterScalarTypeNode`, and on every `DropOperatorNode` in the tree `DropGeneratedDependents` compiles. Mark the whole tree, not only the operators of the type being dropped: a first version that did the latter refused `drop type A` where `B` is `like A`.

None of the new steps run in a loading context. `ClearCachedCatalogObjects` drops objects from the cache alone in one, and the store still holds the operator then.

### What a drop of a generated operator does

For a statement somebody wrote, before the existing `DropGeneratedSorts` and `CheckNoDependents`:

- **Refuse a selector, an accessor, or a special's selector or comparer** while its representation, property or special still refers to it, with the existing `CompilerException.Codes.ObjectHasDependents` and the generator's `Description`. The engine already refuses the selector of a `like` type this way, because a conversion depends on it. `alter type … drop representation` and `drop special` are the supported ways to remove them. Clearing the reference was tried and rejected: a representation with its own accessor code is stored with that code taken from the operator, so with the reference cleared the stored definition no longer compiles and the server does not open; and a special without its operators fails with a null reference on the next load, `alter type` and `drop type`.
- **Drop the generated device maps** of the operator. Find them among the type's dependents by resolving each header and testing `is Schema.DeviceOperator` with the same operator id. The header's `ObjectType` is the map's own class name (`SQLCompare`), never `DeviceOperator`. A map somebody declared (`IsGenerated` false) refuses the drop instead. This step belongs in the engine's own drops too, because `alter type … create special` drops and remakes `IsSpecial`, whose generated map is left behind in the same way; that arm is inferred from the code and was not tried.
- **Drop the type's `UniqueSort` and `EqualitySort`** where the sort's `CompareNode` contains a node whose `Operator` is the one being dropped. Resolve the sort first if only its id is loaded. Go through `DropSortNode`, whose dependents check gives the refusal in the table above. That refusal is what already happens for an `iCompare` the application declared itself, measured. `DropSortNode` needs an equality arm: today it can only name `UniqueSort` or `Sort`.

After the operator is dropped:

- **Clear the type's reference and store the type again**, in one method on `CatalogDeviceSession`, using the undo classes that already exist for it (`ClearScalarTypeEqualityOperatorInstruction` and its two neighbours). Compare by id, since the operator may not be loaded. Store the type after the reference is cleared. The five other `Clear…Instruction` classes in that block are never created and will still not be; delete them.

A replacement the application declares is not put in the type's reference. The reference means "the operator the engine made", and `CompileDeviceScalarTypeMapOperatorMaps` maps whatever is in it to the database's own comparison, which would be wrong for a replacement.

### A catalog already in this state

It stays closed, with error 113239 as today, and is rebuilt from its scripts. The fix stops new ones being made, 4.0 has not been released, and the owner has ruled out repairing an existing catalog in place. Opening it would mean treating a missing object as a deliberate drop, which would hide real damage to a catalog.

## Not in this ticket

- `bug-an-operator-keeps-a-comparison-that-was-dropped`: an operator compiled before the drop goes on using the dropped comparison.
- `bug-a-scripted-type-forgets-its-comparison-was-dropped`: the script of a type with a replaced comparison does not run back in.
- `bug-a-representation-that-reads-itself-crashes-the-next-start`: found while testing this one, separate cause.

## TODO

- Add the reproduction first, as a fixture that restarts a `TestServerInstance` (`GrantInOperatorReloadTest` is the pattern). Cases: the type opens after a drop of each of `iEqual`, `iCompare` and `IsSpecial`; a replacement orders a table the same way before and after a restart where the type had been ordered before the drop; a rolled-back drop leaves the type as it was, also after a restart; a selector, an accessor and a special's comparer are refused; a drop is refused while a key uses the comparison.
- Add a device-map case with no database server, over `TestFramework.SQLRecorder` and the `MSSQLDevice` library: map a `like` type with `alter device … { create type OwnCmp class "SQLDevice.SQLInteger" }`, drop its `iCompare`, then unmap and drop the type. `MSSQLDeviceTranslationGoldenTests` shows how the device is set up.
- Try `alter type … create special` on a mapped type, then unmapping it, and cover it if it fails today.
- Make the change in `DDLNodes.cs` and `CatalogDeviceSession.cs`, and delete the unused undo classes.
- Check `DropGeneratedSorts` for an equality sort. It emits `drop sort <Type>`, which `DropSortNode` reads as the type's *declared* sort, so an application's own `iEqual` with an `EqualitySort` over it may drop the wrong sort or none. Read from the code, not run. Fix it with the new equality arm, with a case, if it is real.
- Add migration notes to `docs/migration-notes/d4-language/comparing-and-ordering-values.md` for the two new refusals and for the order that now changes at once, and run `python tools/docs-migration-notes/check_notes.py`.
- Build `Dataphor.slnx`. Run the new fixture with `CatalogRollbackSnapshotTest`, `AlteredOperatorTest`, `ConcurrentDDLTest`, `DeviceOperatorMapDefaultClassTest`, and the coverage scripts `Types`, `Types.CompoundEquality`, `Types.Coordinate`, `Sorts`, `Operators` and `LibraryTypes`. Name the filters in the handoff.
