description: Removing one of a storage device's settings used to take it out of the saved definition while the running device kept using the old value; the statement that removes it is now refused, so the running server can never disagree with its catalog.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Runtime/RuntimeException.resx, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/DAE.Server.Tests/DeviceClassAttributeDropTest.cs, tests/DAE.Server.Tests/DeviceClassAttributeNameErrorTest.cs, tests/DAE.Server.Tests/DeviceClassAttributeRerunTest.cs, docs/migration-notes/d4-language.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md, docs/migration-notes/d4-transactions.md, docs/developers-guide/d4-catalog.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
Decided by the product's owner, 2026-12-17: **Option B — refuse the statement.** Dropping a class attribute from an object that has a live instance is refused with an error that names the attribute and says what to write instead. Options A (restore the class default by constructing a throwaway object) and C (document the stale value and keep it) were declined. That decision is applied; what follows is the state of the code.

## What the statement does now

```
create device RowLimitDevice class "System.MemoryDevice";
alter device RowLimitDevice alter class { create "MaxRowCount" = "1" };
alter device RowLimitDevice alter class { drop "MaxRowCount" };
```

The third statement is refused with new error 104240, verified by hand through `dataphor d4 run --in-process` over a copied library folder:

> Class attribute "MaxRowCount" cannot be dropped from MemoryDevice "General.RowLimitDevice", because its settings are applied to the running object; set it to the value wanted with alter "MaxRowCount" = "&lt;value&gt;" instead.

Before this change the drop succeeded, the device scripted out with no row limit, and the next insert past the limit failed with *Maximum physical row count (1) exceeded* - naming a setting the catalog no longer held, and holding it in force until the server restarted.

## What changed

- **`AlterNode.AlterClassDefinition(ClassDefinition, AlterClassDefinition, object instance)`** (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:1116`) refuses the statement when `instance != null` and the alteration names any attribute to drop. The check sits straight after the existing class-name refusal and **before** the drop, alter and create loops, so a statement that mixes a drop with creates or alters applies none of them. The error names the first dropped attribute, the instance's type name, and the instance's name where it is a `Schema.Object` (every caller's is).
- **New error code 104240**, `RuntimeException.Codes.ClassAttributeCannotBeDropped`, with its `RuntimeException.resx` entry. Severity is `Application`, the same as `UnimplementedAlterCommand`'s, which is the neighbouring refusal.
- **`AlterClassDefinitionInstruction`** (`src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs:641`) no longer records the instance's properties for the dropped attributes - a statement that reaches the alteration can no longer carry any - and the comment that named *ClassAttributeNotFound from the drop arm* as a case the recording's skip handles is corrected.
- The `NOTE:` above the drop loop that pointed at this ticket is gone; the loop now carries a line saying it is reached only for a definition with no live instance.

**Which objects the refusal reaches.** The three call sites that pass a live instance are all inside `AlterDeviceNode.InternalExecute` (`DDLNodes.cs:3204`, `:3241`, `:3251`): the device's own class definition, an altered device scalar-type map (`alter device D { alter type T alter class { … } }`) and an altered device operator map. Every other caller - scalar types, operators, aggregate operators, representations, property accessors - passes no instance, and a drop on one of those still removes the attribute and still reports *Class attribute "X" not found* (107164) for an unknown name.

## Tests

Three fixtures, all deriving from `DeviceClassAttributeFixture`. One new, two retargeted.

- **`DeviceClassAttributeDropTest`** (new, 2 cases). `TestDroppingAnAttributeOfALiveDeviceIsRefused` verifies the reproduction above: the error arrives by code (through the fixture's `FindError`, the engine wrapping it), its message names `MaxRowCount`, the emitted create statement still carries `"MaxRowCount" = "1"`, and the live device's `MaxRowCount` is still 1. `TestADropMixedWithAnAlterAppliesNeither` verifies that `alter class { alter "IgnoreUnsupported" = "false", drop "MaxRowCount" }` applies neither arm - which is what pins the check to a position before the loops; a check placed after the alter loop passes the first case and fails this one.
- **`DeviceClassAttributeNameErrorTest`** (2 cases retargeted, no behaviour dropped). Both cases - the unknown-name error 107164, and a statement whose second drop fails keeping the attribute its first drop had removed - are now run over an operator (`create operator X() : Guid class "System.NewGuidNode"`), because on a device the refusal pre-empts them. They still cover the behaviour for every object with no live instance, which is where it is now reachable. The partial-drop case asserts through `OperatorScript`; its device-only `MaxRowCount` assertion is gone, an operator having no live property to read.
- **`DeviceClassAttributeRerunTest`** (3 cases retargeted). Each case creates an attribute, alters it, **drops** it and creates it again, so the second run of the create meets a definition without the attribute - so each needs a drop, and so each moved to the same no-instance operator. The defect they guard (one statement's attribute object shared into the live class definition) is in the class definition rather than in any instance, so the operator shows it as well as the device did. **Re-measured both ways on 2026-12-17** with the clone at `AlterNode.AlterClassDefinition` reverted: the prepared-plan case and the loop case go red (the operator scripts out with `"Nonesuch" = "200"`), the plan-cache case stays green - exactly the split the three `NOTE:` comments claim, now for the operator rather than the device. Clone restored and all three green again.

No test for the device type-map and operator-map call sites: they reach the same check through the same function with the same argument.

**Filters run** (implement-stage targeted set, all green):

```
dotnet build Dataphor.slnx
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceClassAttribute|Name=Devices|Name=SerializationDevices|Name=Types|Name=Operators|Name=SystemCatalog"   # 18 passed
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~EngineResourceTest"                                                                                          # 3 passed
```

The five coverage scripts are the ones for the areas the diff touches (devices, types, operators, the system catalog); `EngineResourceTest` is the record of the message-table resource names, which a new `.resx` entry is read through.

## Docs

- **`docs/migration-notes/d4-language.md`** gains the `done` row for the refusal (search terms `alter class`, `drop`, `104240`), and its existing 107164 row is amended to say that on a device, and on a device's type or operator map, that error is no longer reached at all.
- **`docs/migration-notes/d4-transactions.md`**: the rolled-back-attribute row ended *"Dropping an attribute still leaves the property it set in place; nothing about that changed."* It now says the drop is refused on a device instead, and links the D4 language notes.
- **`docs/developers-guide/d4-catalog.md`**: one sentence after the *"Although altering host-implementation structures is allowed"* paragraph.

**A page split came with it, and is the part most worth a reader's eye.** `d4-language.md` stood at 3,902 of its 4,000 words - 98 of room against an entry this subject needs some 170 for - so it was cut a third time, by the documented method rather than by shortening the entry. The two entries about comparing one value with another (the `Binary`/`Graphic` ordering entry and the unresolvable-`iCompare` entry, 939 words with the new page's header) moved verbatim to a new child, `docs/migration-notes/d4-language/comparing-and-ordering-values.md`. Neither row held a link, so nothing was rewritten. The parent measured 3,081 after the cut and 3,390 with its own entry and the 107164 amendment on it. Linked from `docs/migration-notes.md`, `docs/README.md` and `docs/migrating-to-4.0.md`; the two moved `pages.tsv` lines moved with them, the amended 107164 row was re-keyed (`a3ab67ab3341` → `de08eb996d3e`), the new entry got a line, and the split is recorded in `tools/docs-migration-notes/README.md` with the children table and the 369-entries-over-39-pages count brought up to date.

All five docs gates pass: `check_size.py` (0 over), `check_notes.py` (369 entries, 0 errors), `check_links.py` with `--installed-set --index-coverage` (0 errors), `check_d4.py`, `check_quotes.py`, and `python -m unittest discover -s tools/docs-migration-notes` (8 tests).

## What a review should look at

- **The `instance as Schema.Object` fallback** in the new refusal. Every current caller passes a `Schema.Device`, `Schema.DeviceScalarType` or `Schema.DeviceOperator`, so the `== null` arm - which repeats the type name as the object's name - is unreachable from this repository and exists only for a custom C# extension that calls `AlterClassDefinition` with something else. The ticket specified that shape; it is the one piece of the change nothing exercises.
- **The wording of the new error**, which is the ticket's text verbatim: *"because its settings are applied to the running object"* reads as being about the object rather than the attribute, which is what is meant but took a second read. Changing it is a resx edit and nothing tests the text.
- **The child page's framing paragraph**, which is mine rather than moved: whether *comparing and ordering values* is the subject a reader of those two entries would look under, and whether the index blurbs read as the other children's do. The entries themselves are byte-for-byte what they were.
- **Nothing in the tree drops a class attribute.** Verified by grep over every `.d4`, `.d4l`, `.cs`, `.sql` and document in the repository: the only `alter class` statements in the libraries, samples and coverage scripts are three `alter device System.Temp alter class { alter "MaxRowCount" = "-1" }` lines, which the refusal does not touch. So no script, library or golden needed changing, and that is also the evidence behind the ticket's compatibility argument.

Review's own run, one ring wider: the four `DeviceClassAttribute*` fixtures with the five coverage scripts above - the set named under **Filters run** - plus `ConcurrentDDLTest` and `CatalogStoreTest`, which are the neighbouring fixtures over catalog DDL and its undo.
