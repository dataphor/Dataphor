description: Dropping the comparison or equality operator that was generated for an application's own type, which is how one replaces it, leaves the server unable to start again.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Schema/ScalarType.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Compiling/Compiler.cs
repro: verified
severity: corruption
likelihood: unusual
----
# Dropping a type's generated comparison stops the server opening

`create type` generates an equality operator (`iEqual`) and a comparison operator (`iCompare`) for the new type. An application that wants its own has to drop the generated one first, because declaring a second with the same signature is refused. The drop succeeds, and everything works until the server stops. It then cannot start again on that catalog.

## Reproduction

Measured 2026-12-25 with `dataphor d4 run --in-process` and the SQLite catalog store, each case on a fresh instance directory. The second command is a new process that opens the same catalog and evaluates `1`.

| Script | Opening the catalog again |
|---|---|
| `create type OwnCmp like Integer;` | opens |
| the same, then `drop operator iCompare(OwnCmp, OwnCmp);` | *Catalog object header for object id (2392) does not exist in the catalog store* (error 113239) |
| the same, then a replacement `iCompare` declared | the same error |
| `create type CC like String; drop operator iEqual(CC, CC);` | the same error, for the other operator |

## Cause

The stored definition of a type records its two generated operators by number, in the tags `DAE.EqualityOperatorID` and `DAE.ComparisonOperatorID`. `DropOperatorNode` drops the operator and does not clear the type's reference to it or store the type again. In the failing catalog the definition of `OwnCmp` is the only place object 2392 is still mentioned. The next start loads the type and looks the number up. The exact call that does the lookup was not traced.

`CatalogDeviceSession` already has a class for undoing a change to that reference, `ClearScalarTypeComparisonOperatorInstruction`, and nothing creates one.

`DAE.IsSpecialOperatorID` is stored the same way, and so are the selector and accessor operators of a representation. Not tried: whether dropping one of those does the same.

## What is wanted

- After a generated operator is dropped, with or without a replacement, the server stops and starts normally, and the type compares as it did before the restart.
- Rolling back the drop restores the type's reference.
- Decide whether a catalog that is already in this state should open, and what it should report if it does. The owner has ruled out upgrading an existing server or catalog in place, but a 4.0 catalog can get into this state by itself.
