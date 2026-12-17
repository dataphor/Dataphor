description: Removing one of a storage device's settings takes it out of the saved definition but leaves the running device using the old value; the statement that removes it is to be refused instead, so the running server can never disagree with its catalog, and an administrator changes the setting to an explicit value as they already can.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Runtime/RuntimeException.resx, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/DAE.Server.Tests/DeviceClassAttributeFixture.cs, tests/DAE.Server.Tests/DeviceClassAttributeNameErrorTest.cs, tests/DAE.Server.Tests/DeviceClassAttributeRerunTest.cs, docs/migration-notes/d4-language.md, docs/migration-notes/d4-transactions.md, docs/developers-guide/d4-catalog.md
repro: verified
----
Decided by the product's owner, 2026-12-17: **Option B — refuse the statement.** Removing a class attribute from an object that has a live instance is refused with an error that names the attribute and says what to write instead. Options A (restore the class default by constructing a throwaway object) and C (document the stale value and keep it) were declined.

**Why B, which the blocked ticket argued against.** The blocked ticket rejected B because it removes `alter class { drop … }` for devices, and a compatibility-first port should not take a working statement away. The target application does not use it. Crick (the application this port exists to carry, checked 2026-12-17 in its current tree and in every older snapshot in the archive, SVN history included) has 357 `alter class` statements and every one is an `alter`: `alter device System.Temp alter class { alter "MaxRowCount" = "-1" }` before a large load and `… = "5000"` after it, plus one commented-out `alter device Crick.Common.Main alter class { alter "ServerName" = …, … }`. It never uses `create` or `drop` on a class attribute. Nothing in this repository's libraries, samples or coverage scripts uses a drop either. So the refusal costs no known application anything, and it never leaves the running server out of step with its catalog. Crick's own pattern, setting the limit to an explicit value, is the alternative the new error tells the administrator to use.

## The defect being closed

```
create device RowLimitDevice class "System.MemoryDevice";
alter device RowLimitDevice alter class { create "MaxRowCount" = "1" };
create table RowLimitTable in RowLimitDevice { ID : Integer, key { ID } };
insert table { row { 1 ID } } into RowLimitTable;
alter device RowLimitDevice alter class { drop "MaxRowCount" };
insert table { row { 2 ID } } into RowLimitTable;
```

Today the drop succeeds, the device scripts out with no row limit, and the last `insert` fails with *Maximum physical row count (1) exceeded*. It points the administrator at a setting the catalog no longer holds, and the limit stays in force until the server restarts. After this ticket the drop statement itself fails, nothing changes, and the limit stays where both the catalog and the running device agree it is.

## Where it lands

`AlterNode.AlterClassDefinition(ClassDefinition, AlterClassDefinition, object instance)` in `src/engine/DAE/Runtime.Instructions/DDLNodes.cs`. It already refuses to change the *class name* of an object with a live instance (`RuntimeException.Codes.UnimplementedAlterCommand`). Add the matching refusal straight after that check and **before any change is made** to the definition or the instance:

- when `instance != null` and `alterClassDefinition.DropAttributes.Count > 0`, throw. Name the first dropped attribute and the instance's type.

Because the throw comes before the drop, alter and create loops, a statement that mixes a drop with creates or alters changes nothing at all. There is nothing to undo, and the rollback instruction needs no new case.

**Which objects this reaches.** Three call sites pass a live instance, all inside `AlterDeviceNode.InternalExecute`: the device's own class definition, an altered device scalar-type map (`alter device D { alter type T alter class { … } }`), and an altered device operator map. All three have the same half-working drop, so the one check covers them all. Every other caller (scalar types, operators, aggregate operators, representations, property accessors) passes no instance, and their drops are unaffected. On those objects a drop still removes the attribute, and an unknown name still reports *Class attribute "X" not found* (107164).

**The error.** `UnimplementedAlterCommand`'s text, *"{0} cannot be altered in this release"*, reads badly for a drop and gives no way forward. Add a new code to `RuntimeException.Codes`: the next unused number in its range, with the `<summary>` comment in the house form and the matching `RuntimeException.resx` entry. Text:

> Class attribute "{0}" cannot be dropped from {1} "{2}", because its settings are applied to the running object; set it to the value wanted with alter "{0}" = "&lt;value&gt;" instead.

where {1} is the instance's type name (`MemoryDevice`) and {2} is its name where the instance is a `Schema.Object`, else the type name again. Keep the error's severity in line with `UnimplementedAlterCommand`'s.

**Tidy the neighbours.** Remove the `NOTE:` above the drop loop that points to this ticket, and say in one line why the loop is now reached only without an instance. In `AlterClassDefinitionInstruction` (`src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs`), `RecordProperties(alterClassDefinition.DropAttributes)` can no longer record anything for a statement that reaches the alteration. Drop that line, and correct the comment above `RecordProperties` that names "ClassAttributeNotFound from the drop arm" as a case it handles.

## Tests

The refusal breaks five existing tests that drop a device attribute as a step. None of them is *about* devices keeping a dropped value; each uses the drop only to clear the way for something else. Retarget each one, don't delete it:

- `DeviceClassAttributeNameErrorTest` (both cases) covers the unknown-name error and the partial-drop rollback. On a device both are now pre-empted by the refusal, but they still matter for objects with no instance. Move them to an operator with a class definition, as `DeviceClassAttributeRollbackTest`'s no-instance case already does: `create operator X() : Guid class "System.NewGuidNode"`, then `alter operator X() alter class { create "Nonesuch" = "1" }` and so on, asserting through the fixture's `OperatorScript`. The partial-drop case then asserts that `Nonesuch` is still in the operator's script after `drop "Nonesuch", drop "Bogus"` fails. The fixture class name keeps the "Device" prefix; renaming the fixture is not this ticket's job.
- `DeviceClassAttributeRerunTest` (all three cases) creates a row limit, alters it, **drops** it and creates it again, so that the second create runs against a definition that lacks the attribute. The defect it guards (one statement's attribute object shared into the live definition) is in the class definition, not the instance, so retarget it to the same no-instance operator, asserting the operator's script. Keep the `NOTE:` comments, adjusting their wording only where they name a device, and keep the device-specific `MaxRowCount` assertion nowhere: an operator has no live property to read.

New, in a new fixture `DeviceClassAttributeDropTest : DeviceClassAttributeFixture` (one theme per sibling, as the other three are):

- **The reproduction above is refused and changes nothing.** Create the memory device with `MaxRowCount` = `"1"` and drop it. Assert the new error by code (use the fixture's `FindError`, as the name-error test does, since the engine wraps it), that its message contains `MaxRowCount`, that `Script` still carries `"MaxRowCount" = "1"`, and that the live `MaxRowCount` is still 1.
- **A drop mixed with an alter changes neither.** `alter class { alter "IgnoreUnsupported" = "false", drop "MaxRowCount" }` on a device that carries both. Assert the refusal and that `IgnoreUnsupported` is unchanged on the live device and in the script. This pins the check to before the loops.

No test for the device type-map and operator-map sites: they take the same path through the same function.

## Docs

- `docs/migration-notes/d4-language.md`: a new `done` row. *Change:* `alter device … alter class { drop "X" }` (and the same inside an `alter type` or `alter operator` map of an `alter device`) is refused with the new error, where it used to remove the setting from the catalog while the running device went on using it until a restart. *Look for:* `alter class`, `drop`, the new code. *What to do:* set the setting to an explicit value with `alter "X" = "<value>"` (for `MaxRowCount`, `"-1"` means unlimited). Also amend the existing 107164 row, which says the unknown-name error applies to `alter ... alter class { drop "X" }` generally: on a device the refusal now comes first.
- `docs/migration-notes/d4-transactions.md`: the rolled-back-attribute row ends *"Dropping an attribute still leaves the property it set in place; nothing about that changed."* Replace that sentence with one saying that a drop on a device is now refused (see the D4 language notes).
- `docs/developers-guide/d4-catalog.md`: after the paragraph beginning *"Although altering host-implementation structures is allowed"*, add one sentence: a class attribute cannot be dropped from a device, or from a device's type or operator map, because those objects are already running; change it to an explicit value instead.

## TODO

- Add the new error code to `RuntimeException.Codes` with its `.resx` text.
- Add the refusal in `AlterNode.AlterClassDefinition` after the class-name check, before any change; replace the drop loop's `NOTE:`.
- Remove the now-dead drop recording in `AlterClassDefinitionInstruction` and correct its comment.
- Retarget `DeviceClassAttributeNameErrorTest` and `DeviceClassAttributeRerunTest` to a no-instance operator.
- Add `DeviceClassAttributeDropTest` with the two cases above.
- Update the three docs.
- Run `DAE.Server.Tests` (the `DeviceClassAttribute*` fixtures first, then the project).
