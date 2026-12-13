description: Building a database object from a statement should not change the statement, and in two places it still does. One of them can make re-running the same statement that adds an operator mapping to a storage device be refused for a permission the statement never needed; the other leaves an out-of-date spelling of a setting in the script Dataphor writes out for a table's rule.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Server/ServerPlan.cs, tests/DAE.Server.Tests/CreateStatementTagRerunTest.cs, tests/DAE.Server.Tests/DeviceTranslationGoldenTests.cs, docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md, docs/migration-notes/d4-language/printed-and-scripted-d4.md
repro: static
difficulty: medium
----
## The rule these two break

Compiling a statement must not change the statement. The compiler is handed a parsed statement and builds schema objects and plan nodes from it; the parsed statement stays the caller's, and callers run the same one more than once - a statement plan a client prepares and executes again, a plan the engine cached, a library script replayed on a catalog rebuild. Every edit the compiler makes to the statement it was given is a difference between the first run and the next. Five earlier passes each found one instance of this and fixed it (`bug-remembered-statement-applies-a-changed-setting`, `bug-altered-tags-rewrite-the-create-statement`, `bug-view-tags-lose-to-tags-inherited-from-the-source`, the review of `bug-a-held-query-plan-keeps-answering-from-a-stale-catalog`, and `bug-altered-key-and-order-tags-rewrite-the-create-statement`). These are two more, each a one-line difference from a sibling site a few dozen lines away that already does it right. `debt-compiling-a-statement-must-not-change-the-statement` is the general check that would catch the rest, and it waits on this ticket.

Both arms were read from the code, not measured; each arm below says what would confirm it, and both are confirmed by the test the arm asks for.

## Arm one: a device operator map fills its class into the statement

A storage device maps a D4 operator onto something the back-end database understands, and the mapping may name the .NET class that does the work or leave it out and let the device supply its default - which is how the SQL devices' maps are written, with a `Storage.TranslationString` tag and no `class` clause.

`Compiler.CompileDeviceOperatorMap` (`src/engine/DAE/Compiling/Compiler.cs:9447`) fills that default in by assigning it **into the statement's own map definition** and records in a local that it was the engine's default rather than the caller's:

```csharp
bool isSystemClassDefinition = false;
if (deviceOperatorMap.ClassDefinition == null)
{
    deviceOperatorMap.ClassDefinition = device.GetDefaultOperatorClassDefinition(deviceOperatorMap.MetaData);
    isSystemClassDefinition = true;
}
...
if (!isSystemClassDefinition)
    plan.CheckRight(Schema.RightNames.HostImplementation);
```

The next time the same statement is used, the definition is no longer null, so `isSystemClassDefinition` stays false and the compiler demands the right to host an implementation (`Schema.RightNames.HostImplementation`) - a right check the first use deliberately skipped. So an `alter device` that creates an operator map with no `class` clause succeeds the first time and can be refused the next, for a user who may alter the device but may not host an implementation.

`Compiler.CompileDeviceScalarTypeMap`, fifty lines above at `:9380`, is the same code for the type half of a device's maps and already reads the definition into a local (`ClassDefinition classDefinition = deviceScalarTypeMap.ClassDefinition;`) and uses the local everywhere after. **The fix is to make the operator half match it**: read into a local, assign the default to the local, and use the local at the four places below that read `deviceOperatorMap.ClassDefinition` (the null re-test, `plan.CreateObject`, the `DeviceOperatorClassExpected` error, `plan.CheckClassDependency`, and the assignment to `deviceOperator.ClassDefinition`). Nothing else has to change: `Schema.DeviceOperator.ClassDefinition`'s setter already stores a clone (`src/engine/DAE/Schema/Device.cs:661`), which `bug-remembered-statement-applies-a-changed-setting` put there.

One thing to know before writing the test: this map is built while the statement **executes**, not while it compiles. `AlterDeviceNode` holds the parsed `alter device` statement and calls `Compiler.CompileDeviceOperatorMap` from `InternalExecute` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:2960`), so the edit lands in the tree the node is holding.

## Arm two: a row constraint's deprecated setting is rewritten in the statement

A table rule - a `constraint` clause - may carry the deprecated tag `Storage.Enforced`, which says whether the engine polices it. `Compiler.GetEnforced` translates that spelling to the current one, `DAE.Enforced`, **in whichever tag collection it is handed**: it removes the old tag, adds the new one and reports a deprecation warning.

`Compiler.CompileRowConstraint` (`:3818`) merges a copy of the statement's tags onto the new constraint and then calls `GetEnforced` on *the statement's* collection:

```csharp
newConstraint.MergeMetaData(constraint.MetaData);
newConstraint.Enforced = GetEnforced(plan, constraint.MetaData);
```

`Compiler.CompileTransitionConstraint`, under ninety lines below at `:3905`, is the same code for the other kind of table rule and calls it on *the constraint's*:

```csharp
newConstraint.MergeMetaData(constraint.MetaData);
newConstraint.Enforced = GetEnforced(plan, newConstraint.MetaData);
```

So for a row constraint the rewrite lands in the statement - which is this defect - and the live constraint keeps the deprecated spelling and never gets the current one, where a transition constraint gets the current one. Whether the rule is policed is read off the rewritten collection either way, so both kinds police correctly and the fix changes nothing about enforcement; what differs is the tag spelling in the create script the catalog emits for a row constraint written with `Storage.Enforced`, and that the deprecation warning is reported once per statement rather than once per compile. **The fix is the one-word difference between the two call sites** - `constraint.MetaData` becomes `newConstraint.MetaData` - not a copy of anything.

Every other caller of `GetEnforced`, `GetIsSparse` and `ProcessIsClusteredTag` already passes the object's own collection; this is the last one that does not. The accepted-tradeoff `NOTE:` above `Compiler.GetEnforced` (`:3177`) says that these helpers now rewrite "the object's copy rather than the statement's own tags" and that the repeated warning was weighed and kept - that note becomes fully true once this site is fixed, and the warning arm of it already has a test (`CreateStatementTagRerunTest.TestPreparedCreateStatementReportsADeprecatedKeyTagOnEachCompile`).

## What each arm should read after the fix

**Arm one.** A prepared `alter device` whose operator map has no `class` clause, executed once: the statement's own map definition still has no class definition afterwards. `ServerPlan.SourceStatement` is public (`src/engine/DAE/Server/ServerPlan.cs:103`), so a test can cast the `IServerStatementPlan` to `ServerStatementPlan`, read the `AlterDeviceStatement` it holds and assert that `CreateDeviceOperatorMaps[0].ClassDefinition` is null. That is the defect itself, at the lowest layer that shows it; the refused right is the consequence, and reaching it needs a second user with the device's `Alter` right and without `System.HostImplementation`, which is a lot of setup for a fact this assertion already settles - say so in the test's own remarks rather than building it.

The device has to be one whose `GetDefaultOperatorClassDefinition` answers something: only `SQLDevice` overrides it (`libraries/SQLDevice/Source/SQLDevice.cs:433`), and only for a map carrying a `Storage.TranslationString` tag. `DeviceTranslationGoldenTests` and `DeviceCoverageCorpus` build SQL Server devices in process with no database server behind them and are the precedent for the fixture; a map in the shape the devices' own `SystemCatalog.d4` uses - `create operator <name>(<signature>) static tags { Storage.TranslationString = "..." }` - is what to prepare.

**Arm two.** A table with a row constraint written `tags { Storage.Enforced = "false" }`: the live constraint carries `DAE.Enforced = "true"` and no `Storage.Enforced` (`GetEnforced` inverts the value of the old spelling - read the current behaviour off `CompileTransitionConstraint`, do not assume), and the create script the catalog emits for the table says the same; a transition constraint written the same way reads the same as it does today. `CreateStatementTagRerunTest` is the fixture - it already derives from `DeviceClassAttributeFixture` for `CatalogObject` and `Script`, which is exactly what this needs - and the case belongs beside its deprecated-tag case.

## Edge cases and interactions

- **Arm one, a map that names its class.** The caller's own definition must still reach `plan.CheckClassDependency` and the right check, unchanged. Covered by reading the fix: the local starts as the statement's definition, so the non-null path is byte-identical to today's.
- **Arm one, a device with no default.** `Schema.Device.GetDefaultOperatorClassDefinition` returns null for every device but a SQL one, and a SQL device returns null for a map with no `Storage.TranslationString` tag; the compiler then throws `DeviceOperatorClassRequired`. The local must be re-tested for null exactly where the field is re-tested today, or that error becomes a null reference. By inspection.
- **Arm one, a catalog load.** A device scalar type or operator map is stored as the `alter device` statement that creates it, and loading one runs `AlterDeviceNode` in a loading context. The fix must not change what a load builds: the local carries the same value the field did, and `deviceOperator.ClassDefinition` is assigned the same thing. By inspection, and the whole suite loads devices at every server start.
- **Arm one, the clone the schema setter makes.** `deviceOperator.ClassDefinition = classDefinition` stores a clone, so the live object never shares the definition the device's `GetDefaultOperatorClassDefinition` returned - which matters because that method builds a fresh definition per call anyway. By inspection; `DeviceClassAttributeRerunTest` already covers the class-definition sharing this depends on.
- **Arm two, a constraint with no tags at all.** `GetEnforced` is handed `newConstraint.MetaData`, which `MergeMetaData` leaves null when the statement had no tags. `MetaData.GetTag(null, ...)` is the static form and tolerates null - check it, because the statement's collection was never null at this site in the same way. By inspection plus the existing coverage scripts, which create hundreds of untagged row constraints.
- **Arm two, a constraint tagged `Storage.Enforced` inside an `alter table`.** `CompileRowConstraint` is reached from `CompileTableVarConstraint` for both `create table` and `alter table ... create constraint`; both go through the one fixed line. By inspection.
- **Arm two, what the catalog already holds.** A row constraint created before this change is stored with `Storage.Enforced` in its script and keeps it; nothing rewrites stored scripts. So a catalog rebuilt from a stored script and one rebuilt from the library's own source differ in that tag's spelling for such a constraint, exactly as the sibling view-tags fix already records for views. This belongs in the migration note, not in a test.
- **Both arms, the deprecation warning.** Arm two moves one warning from once-per-statement to once-per-compile; the existing key case pins the same behaviour for keys, so the new case need not re-pin it - it must simply not contradict it.
- **Interaction with the guard.** `debt-compiling-a-statement-must-not-change-the-statement` depends on both arms landing; its check sees arm one only after the statement executes, which is why it verifies after execution as well as after compilation.

## Not in scope

`Compiler.CompileIndexerExpression` (`:13060`) writes a resolved `by` clause into the indexer expression it was given, which is long-standing and deliberate - the plan node keeps that expression and re-emits it, so a view defined with `T[x]` is stored as `T[x by { ID }]`. Changing it would change what the catalog emits. Leave it alone; the guard ticket exempts it and puts a `NOTE:` at the site.

## Tasks

- [ ] Arm one: read `deviceOperatorMap.ClassDefinition` into a local in `Compiler.CompileDeviceOperatorMap` and use the local at every read below, matching `CompileDeviceScalarTypeMap`. Leave a short comment saying why the default is not written back.
- [ ] Arm one: add the fixture and case described above - a prepared `alter device` creating an operator map with no `class` clause, executed once, then the statement read back through `ServerPlan.SourceStatement`. Put it where the SQL-device-without-a-server precedent is easiest to reuse; a new small fixture is fine if `DeviceTranslationGoldenTests` does not fit.
- [ ] Arm two: change `GetEnforced(plan, constraint.MetaData)` to `GetEnforced(plan, newConstraint.MetaData)` in `Compiler.CompileRowConstraint`, and check the null case named above.
- [ ] Arm two: add the case to `tests/DAE.Server.Tests/CreateStatementTagRerunTest.cs`, reading both the live constraint's tags and the emitted create script, next to a transition constraint written the same way.
- [ ] Build (`dotnet build Dataphor.slnx`) and run the targeted tests only: the fixtures above by name, `CreateStatementTagRerunTest`, `DeviceClassAttributeRerunTest`, `HeldPlanStalenessTest`, and the coverage scripts for constraints and for devices (`--filter`, per the root `AGENTS.md`). Name the filters in the handoff.
- [ ] Migration notes, in the same commit: arm one on `docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md` (a re-used `alter device` plan is no longer refused for a right the statement never needed), arm two on `docs/migration-notes/d4-language/printed-and-scripted-d4.md`, where the existing tag-rewrite row already describes this family - decide whether arm two is an addition to that row or a row of its own and say which in the handoff. Each needs a `Look for` cell. Run `python tools/docs-migration-notes/check_notes.py`.
- [ ] No known-defects row: the five sibling fixes in this family all took migration-note entries and no `K` row, and `docs/modernization-plan/known-defects.md` has none about statements being edited. Say so in the handoff rather than adding one.
- [ ] No architecture text: `docs/architecture/sessions-processes-plans.md` is the page that would own it and is at 1,491 of its 1,500-word cap (measured 2026-12-13), so nothing here may grow it. The rule lives in the code comments and in the migration notes.
