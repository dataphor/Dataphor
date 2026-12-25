description: Some tags on a stored operator tell the server how it may treat that operator, for example that its result must not be computed in advance. Changing only those tags is saved and shown, but the running server ignores the change until it is restarted.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Schema/OperatorSnapshot.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/DAE.Server.Tests/OperatorCharacteristicTagTest.cs
repro: verified
severity: edge-case
likelihood: unusual
tradeoffs: These tags are nearly always written with the operator when it is created, 3.1 behaved the same way, and a restart or an alter that also gives the body applies them, so few sites would notice.
----
# Altering only an operator's tags has no effect until a restart

## What happens

Six tags override what the compiler works out about an operator: `DAE.IsRemotable`, `DAE.IsLiteral`, `DAE.IsFunctional`, `DAE.IsDeterministic`, `DAE.IsRepeatable` and `DAE.IsNilable`. An aggregate operator has two more, `DAE.IsOrderDependent` and `DAE.Initialization.StackDisplacement`. The engine copies them onto the operator when it compiles it. `alter operator X() alter tags { ... }` with no body changes the stored tags and compiles nothing, so the running operator keeps its old settings while `Script` shows the new tag.

Measured 2026-12-24 with `dataphor d4 run --in-process`:

```d4
create operator TagNil(A : Integer) : Integer begin result := A; end;
alter operator TagNil(Integer) alter tags { create DAE.IsRemotable = "false" };
```

`(Objects where Name like 'General.TagNil%')[].IsRemotable` is `true` after these two statements. After a restart, one call of the operator and an unrelated tag change (which rewrites the stored row the query reads), it is `false`. The other tags are read in the same place and were not measured.

## Expected

After the statement, the running operator has the characteristics a restart would give it, and a rollback puts the old ones back. Dropping such a tag returns the operator to what its body implies.

## What a fix has to deal with

- `AlterOperatorNodeBase.AlterOperator` in `DDLNodes.cs` takes a separate path when the statement changes only tags. An alter that also gives a body already applies the tags, through `Compiler.ApplyCharacteristicTags`.
- Applying a tag is only an assignment. Dropping one needs the value the body implies, which only a compile works out. A host-class operator has no body to compile, and its values before the tags are those of `Operator.ResetCharacteristics` followed by `DetermineRemotable`.
- A body alter refuses an operator that something else depends on (`CheckNoDependents`); a tags-only alter does not, and existing scripts may rely on that. What depends on the operator was compiled with the old settings.
- `alter operator ... alter class ... alter tags` on an operator that is wholly host classes compiles nothing either, and has the same gap.
