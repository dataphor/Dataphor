description: Dropping a type that has both a constraint and a special value fails with an internal error. It worked until the fix for dropped comparisons landed on 2026-12-25, and the full test run on CI is red because of it. The cause is known and a one-line fix has been tried.
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, tests/DAE.Server.Tests/GeneratedOperatorDropTest.cs
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
difficulty: easy
repro: verified
----
# A type with a constraint and a special value cannot be dropped

## Reproduction

Run 2026-12-25 at `63b69b19` with `dataphor d4 run --in-process`, an empty library folder and a new catalog:

```
create type T like String { constraint TV Length(value.Value) = 3, special Unknown T("999") };
drop type T;
```

The second statement fails with *Could not resolve object for ID (2390) and name "TV"*. The coverage script `DML`, which is what fails on CI, reaches the same error through its type `ShortID`.

It is not limited to `drop type`. On the same type, `alter type T { drop constraint TV, drop special Unknown };` fails in the same way.

## Cause

`drop type` first runs an `alter type` statement that drops the type's constraints, default and special values, in that order (`DropScalarTypeNode.DropChildObjects`). Dropping a constraint removes it from the type in memory only (`CatalogDeviceSession.DropScalarTypeConstraint`). The catalog store keeps its row, and so its dependency on the type, until the statement ends and the whole type is stored again.

Dropping the special value drops its generated operators. `DropOperatorNode.DropDeviceOperatorMaps` then asks the store for every dependent of the type and resolves each one, looking for device maps. The store still lists the constraint, the type in memory no longer has it, and resolving it fails.

## Fix

Resolve only dependents that are catalog objects in their own right. A device operator map always is one; a constraint, default, column or special value is a part of another object, and its header carries that object's ID in `CatalogObjectID` (`-1` for a catalog object). In `DropDeviceOperatorMaps`:

```csharp
if ((header.CatalogObjectID < 0) && (header.ResolveObject(program.CatalogDeviceSession) is Schema.DeviceOperator map) && (map.Operator.ID == _dropOperator.ID))
```

It also means the types and tables that own such parts are no longer loaded just for this search. The method's `NOTE:` says that it "loads every dependent of the type", so adjust that sentence, and say in the comment why parts are skipped.

Tried in a separate worktree, not in this tree:

- The two statements above, and the `alter type` form, succeed.
- So do types with neither, with the constraint only, with the special value only, and with both where the special value is dropped first.
- A longer script succeeds that alters the constraints, default and special values of a type a table column uses, then drops its comparison, the table and the type.
- `DML` passes, as do all of `GeneratedOperatorDropTest` and `RolledBackDropTest`. That run also contained the fix from `bug-rolling-back-a-new-memory-device-reports-an-internal-error`, which is separate and is not needed for these results: the scripts in the three items above ran with this fix alone.

`DropGeneratedDependents` resolves dependents too, but only generated ones, and `drop type` calls it after the `alter type` statement has stored the type. It needs no change.

## TODO

- Make the change in `DropDeviceOperatorMaps` and update its comment.
- Add one case to `GeneratedOperatorDropTest` with the two statements above and the `alter type` form. No device or restart is needed.
- Build, then run `GeneratedOperatorDropTest` and the coverage script `DML` (`--filter "FullyQualifiedName~GeneratedOperatorDropTest|Name=DML"`). They can run as two processes at the same time. Add the `Types*` coverage scripts.
- No migration note: the fault existed only between two commits on this branch.
