description: Dropping the comparison or equality operator that was generated for an application's own type, which is how one replaces it, left the server unable to start again, and left lists already in use sorted by the old comparison. Both are fixed; this is the review of that fix.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Schema/ScalarType.cs, src/engine/DAE/Language.D4/Language.cs, src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/GeneratedOperatorDropTest.cs, tests/DAE.Server.Tests/CatalogRollbackSnapshotTest.cs, docs/migration-notes/d4-language/comparing-and-ordering-values.md, tools/docs-migration-notes/pages.tsv
difficulty: hard
repro: verified
severity: corruption
likelihood: unusual
----
# Dropping a type's generated comparison stops the server opening

## The defect

`create type` makes several operators for the new type: equality `iEqual`, comparison `iCompare`, `IsSpecial`, a selector and accessors for each representation, and a selector and comparer for each special value. Each records what it was made for, its *generator* (`Schema.Object.Generator`).

`Plan.AttachDependency` records a dependency on such an operator as a dependency on its generator. So a drop of the operator found nothing that used it and went ahead, leaving three things behind: the type's stored reference to it (error 113239 on the next start, or at the type's first use), the sorts the engine keeps for the type (`<Type>UniqueSort`, `<Type>EqualitySort`), which went on running the dropped operator, and the maps generated for it in any SQL device the type is mapped into.

## What changed

All of it is in `DropOperatorNode` (`DDLNodes.cs`) unless another place is named.

- **Two kinds of drop.** `DropOperatorNode.IsOwnerChanging` is true where the engine drops the operator as a part of altering or dropping the type. It is set at all 12 sites in `AlterScalarTypeNode`, through the new `DropOwnedOperator`, and on every operator drop in the two scripts `DropGeneratedDependents` compiles, through `MarkOwnerIsChanging`.
- **A statement somebody wrote** is now refused with the existing error 105171 where the operator is a selector, an accessor, or a special's selector or comparer that its owner still refers to (`CheckOwnerCanDoWithout`).
- **The type's two sorts** are dropped where their expression calls the operator (`DropSortsMadeFrom`). They go through `DropSortNode`, whose own check refuses the drop while a key or an order over the type exists.
- **The generated device maps** of the operator are dropped, also in the engine's own drops (`DropDeviceOperatorMaps`). A map somebody declared refuses the drop.
- **The type's reference** is cleared and the type stored again, by the new `CatalogDeviceSession.ClearScalarTypeGeneratedOperator`, with an undo record.
- None of this runs in a loading context, where objects leave the cache only.
- The five undo classes that were never created are deleted from `CatalogDeviceSession`.

### A second defect, fixed here

The ticket suspected that an equality sort was dropped as the type's declared sort. It was, because `Sort.EmitDropStatement` had no way to say which sort it meant. Measured on the unchanged engine: once `Distinct` had been used over a list of a type, neither an `iEqual` the application declared for it nor the type itself could be dropped; both were refused, naming `<Type>EqualitySort`. `DropSortStatement`, `CompileDropSortStatement` and `DropSortNode` now carry `IsEquality` beside `IsUnique`. D4 has no syntax for either, so emitted text is unchanged.

## Tests added

`GeneratedOperatorDropTest`, nine cases, each with a server of its own:

| Test | What it verifies |
|---|---|
| `ATypeLoadsAfterADropOfItsGeneratedOperators` | after a restart, a type works whose `iEqual`, `iCompare` or `IsSpecial` was dropped, and a two-property type without `iEqual` |
| `AReplacedComparisonOrdersTheSameBeforeAndAfterARestart` | a type already ordered once is ordered by the replacement at once and after a restart |
| `AReplacedEqualityIsTheOneAListIsSearchedWith` | the same for `Distinct` over a list; the type's declared sort survives a drop of `iEqual` |
| `ATypeWhoseListsWereSearchedIsDropped` | the second defect: `drop type` after `Distinct` |
| `ARolledBackDropLeavesTheTypeAsItWas` | the reference and the order are back after a rollback, also after a restart |
| `AnOperatorItsOwnerCannotDoWithoutIsNotDropped` | the five refusals, and that `drop special` and `drop type` still work |
| `AComparisonAKeyUsesIsNotDropped` | the refusal names the sort and the table; the drop works once the table is gone |
| `ATypeIsStillDroppedWithATypeLikeIt` | the engine's own drops are not refused |
| `TheDeviceMapOfADroppedOperatorGoesWithIt` | a declared map refuses; `create special` leaves no old `IsSpecial` map; a type is unmapped and dropped after its `iCompare` was dropped and the server restarted. No database server is needed |

`CatalogRollbackSnapshotTest` has one new case, `DropTypeComparison`: a rolled-back drop puts back the type's reference and its sort in memory.

## What was run

Debug only. `dotnet build Dataphor.slnx`: 0 errors. Then `dotnet test tests/DAE.Server.Tests --no-build --filter …`, exit code 0 each time:

- `FullyQualifiedName~GeneratedOperatorDropTest|FullyQualifiedName~AlteredOperatorTest|FullyQualifiedName~DeviceOperatorMapDefaultClassTest`: 23 passed
- `FullyQualifiedName~CatalogRollbackSnapshotTest|FullyQualifiedName~ConcurrentDDLTest`: 107 passed
- `Name=Types|Name=Types.CompoundEquality|Name=Types.Coordinate|Name=Sorts|Name=Operators|Name=LibraryTypes`: 6 passed

`check_notes.py`, `check_size.py`, `check_links.py` and `check_paths.py` report no errors.

By hand, with `dataphor d4 run --in-process`: `ScriptDrop` of a compound type with a special, and of a `like` type with a table and another type on it, still runs; `create special` and `drop special` work on a type whose `IsSpecial` was dropped, after a restart; `ScriptLibrary('General')` runs with such types in it.

Before the fix, seven of the first eight cases failed on the unchanged engine. Two of those have changed since and were not run against it in their present form: the rollback case, which had failed through a mistake in the test, and the equality case, now over a two-property type. `ATypeWhoseListsWereSearchedIsDropped` was split out later; its defect was measured by hand only.

## Worth checking in review

- **Not run:** the device translation goldens, the library registration and sample corpora, and the other `Catalog*` and `Library*` fixtures. Every `drop type` and `alter type` now takes the changed path, and the corpora exercise it most widely.
- **A refused drop may have done part of its work.** The order is owner check, sorts, device maps. A declared device map therefore refuses after the type's sort has gone. The engine makes the sort again at its next use, so nothing is lost. Whether a failed statement outside a transaction is undone was not checked.
- **`create special` on a mapped type.** The ticket inferred that a leftover `IsSpecial` map would stop the type being unmapped. Tried on the unchanged engine, unmapping worked, also over a restart. The store did keep a map naming a dropped operator. It is now removed.
- **`Distinct` and a type held as a number.** `NativeSet` compares only values with the same .NET hash, so a replaced `iEqual` that joins two different integers is still not asked. A `NOTE:` there already records this as a deliberate limit; it is why the equality case uses a two-property type.
- **A type whose equality was dropped and not replaced** cannot be given a special: `alter type E { create special … }` on a two-property type answered *Non-fatal compiler errors encountered*. That seems right, since a special is recognised by `=`, but the inner message was not looked at.
- **Tripwire recorded in the code:** a `NOTE:` on `DropDeviceOperatorMaps` says it loads every dependent of the type and starts the devices they are in, and names the store table to read instead if that is ever slow or fails because a device is out of reach.

Decided in the ticket and not reopened: a catalog already in this state still fails with 113239 and is rebuilt from its scripts, and a replacement the application declares is not put in the type's reference. Still open in the backlog: `bug-an-operator-keeps-a-comparison-that-was-dropped`, `bug-a-scripted-type-forgets-its-comparison-was-dropped` and `bug-a-representation-that-reads-itself-crashes-the-next-start`.
