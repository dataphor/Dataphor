description: Dropping a type that has both a constraint and a special value failed with an internal error, which made the full test run on CI red. It is fixed, with a test that reproduces it.
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, tests/DAE.Server.Tests/GeneratedOperatorDropTest.cs
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
difficulty: easy
repro: verified
----
# A type with a constraint and a special value can be dropped again

## The fault

One statement that dropped a type's constraint and then its special value failed with *Could not resolve object for ID (…) and name "TV"*. `drop type` runs such a statement itself, and `alter type T { drop constraint TV, drop special Unknown };` failed in the same way.

Dropping the special value drops its generated operators, and `DropOperatorNode.DropDeviceOperatorMaps` then resolves every dependent of the type that the catalog store lists, looking for device maps. The constraint was already gone from the type in memory, but the store lists it until the statement ends and the type is stored again.

## The change

`DropDeviceOperatorMaps` in `DDLNodes.cs` skips a dependent that is a part of another object (`header.CatalogObjectID` is not negative): a constraint, default, column or special value. A device operator map is always a catalog object of its own, so none is missed. The method's remarks say why parts are skipped, and its `NOTE:` now says "every other dependent".

## Tests

- Added `GeneratedOperatorDropTest.AConstraintAndASpecialAreDroppedTogether`: `drop type` and the `alter type` form each succeed on a type with a constraint and a special value, and the altered type then accepts a value the constraint refused. Before the fix, both statements failed in this test.
- `TheDeviceMapOfADroppedOperatorGoesWithIt`, in the same fixture, is the existing case that shows device maps are still found and dropped.

Run in Debug, 15 of 15 passed, and the statement-change check reported no change: `--filter "FullyQualifiedName~GeneratedOperatorDropTest|Name=DML|Name=Types|Name=Types.CompoundEquality|Name=Types.Coordinate|Name=Types.Length"`. `DML` is the coverage script that failed on CI.

## For the reviewer

- Not run here: `RolledBackDropTest` (it passed with this fix in the fix stage's separate worktree), the other coverage scripts, and any live database server.
- There is no migration note, because the fault existed only between commits on this branch.
- `DropGeneratedDependents` also resolves dependents, but only generated ones, and `drop type` calls it after the type is stored again. It is unchanged. That comes from the fix stage's reading of the code; no test here targets it.
