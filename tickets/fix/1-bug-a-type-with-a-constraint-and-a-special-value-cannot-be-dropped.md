description: Dropping a type that has both a constraint and a special value fails with an internal error. It worked until the fix for dropped comparisons landed on 2026-12-25, and the full test run on CI is red because of it.
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Schema/Device.cs, tests/DAE.Server.Tests/GeneratedOperatorDropTest.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/DML.d4
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
difficulty: easy
repro: verified
severity: wrong-result
likelihood: normal-use
----
# A type with a constraint and a special value cannot be dropped

## Reproduction

Measured 2026-12-25 at `d8756611` with `dataphor d4 run --in-process`, an empty library folder and a new catalog:

```
create type T like String { constraint TV Length(value.Value) = 3, special Unknown T("999") };
drop type T;
```

The second statement fails with *Could not resolve object for ID (2390) and name "TV"*.

| Declared on the type | `drop type T` |
|---|---|
| nothing | works |
| the constraint only | works |
| the special value only | works |
| both | fails |
| both, then `alter type T { drop special Unknown }` | works |

## Where CI sees it

The coverage script `DML` fails in Debug and Release on `53fa6b14`, the implement commit of `bug-dropping-a-types-generated-comparison-stops-the-server-opening`. The run on `fd973f82`, two commits earlier, passed. It fails the same way locally: `dotnet test tests/DAE.Server.Tests --filter Name=DML`, about 4 seconds. The script ends by dropping a type `ShortID` that has both. The earlier ticket's review ran a selection of scripts that did not include `DML`.

## Likely cause

Read from the diff, not confirmed by a change. `DropOperatorNode.InternalExecute` now calls `DropDeviceOperatorMaps` for a drop the engine makes itself (`IsOwnerChanging`) as well as for one somebody wrote. That method resolves every dependent of the type to find device maps among them. While a type is being dropped its constraints have already gone, so resolving one fails. The constraint is still listed as a dependent at that point; why was not traced.

## Expected

- The type is dropped, as before, in all five rows of the table.
- What the earlier fix gained stays: a generated device map goes with its operator in the engine's own drops too, and `GeneratedOperatorDropTest` passes.
- A regression case for the two statements above. `DML` alone covers it only as a side effect.

## A second fault in the same output

In `DML`, which has devices running, the error reported first is another one: *Exceptions occurred during rollback: NullReferenceException*, from `DeviceSession.InTransaction` (`Device.cs`, line 1918) called by `MemoryDeviceSession.AfterCatalogRollback` (`MemoryDevice.cs`, line 554). The rollback after the failed drop fails too, and hides the real cause. It does not appear in the two-statement reproduction, which declares no device. Find out whether an ordinary failed statement can reach it. If it is separate, file it on its own rather than widening this ticket.
