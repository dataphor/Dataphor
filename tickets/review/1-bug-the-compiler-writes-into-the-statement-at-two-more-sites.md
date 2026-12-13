description: Building a database object from a statement should not change the statement, and in two places it still did. One of them could make re-running the same statement that adds an operator mapping to a storage device be refused for a permission the statement never needed; the other left an out-of-date spelling of a setting in the script Dataphor writes out for a table's rule. Both are fixed, each with a test.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, tests/DAE.Server.Tests/DeviceOperatorMapDefaultClassTest.cs, tests/DAE.Server.Tests/CreateStatementTagRerunTest.cs, docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md, docs/migration-notes/d4-language/printed-and-scripted-d4.md, tools/docs-migration-notes/pages.tsv
----
## What landed

Two one-site fixes in `src/engine/DAE/Compiling/Compiler.cs`, each of them a one-line difference from a sibling site a few dozen lines away that already did the right thing. The rule is the one the five earlier passes in this family each fixed one instance of: compiling a statement - or, in arm one's case, executing it - must not change the statement, because callers run the same parsed statement again (a plan a client prepares and executes twice, a plan the engine cached, a library script replayed on a catalog rebuild).

**Arm one - `Compiler.CompileDeviceOperatorMap` (`:9447`).** A device operator map with no `class` clause takes the device's default class. The default was assigned *into the statement's own map definition*, and a local flag recorded that it was the engine's rather than the caller's; on the next compilation the definition was no longer null, the flag stayed false, and the compiler demanded `System.HostImplementation` - a right the first use deliberately skipped. The fix reads the definition into a local and uses the local at every read below (the null re-test, `plan.CreateObject`, the `DeviceOperatorClassExpected` error, `plan.CheckClassDependency`, and the assignment to `deviceOperator.ClassDefinition`), matching `CompileDeviceScalarTypeMap` at `:9380`. A comment at the site says why the default is not written back. Nothing else had to change: `Schema.DeviceOperator.ClassDefinition`'s setter already stores a clone.

**Arm two - `Compiler.CompileRowConstraint` (`:3827`).** One word: `GetEnforced(plan, constraint.MetaData)` became `GetEnforced(plan, newConstraint.MetaData)`, which is what `CompileTransitionConstraint` (`:3915`) already passed. `GetEnforced` translates the deprecated tag `Storage.Enforced` into the current `DAE.Enforced` in whichever collection it is handed, so for a row constraint the rewrite landed in the statement and the live constraint kept the old spelling and never got the new one. Whether the engine polices the rule is read off the rewritten collection either way and is unchanged; what changes is the tag spelling the live constraint carries and the one the emitted create script says.

The accepted-tradeoff `NOTE:` above `Compiler.GetEnforced` (`:3170`) already reads as though this site were fixed ("the object's copy rather than the statement's own tags"). It is now true, and needed no edit.

## Tests added, and what each verifies

| Test | Verifies |
|---|---|
| `DeviceOperatorMapDefaultClassTest.TestAnExecutedOperatorMapLeavesNoClassDefinitionInItsStatement` (new fixture) | A prepared `alter device` creating an operator map with no `class` clause, executed once, leaves `CreateDeviceOperatorMaps[0].ClassDefinition` null in the `AlterDeviceStatement` the plan holds (read back through `ServerPlan.SourceStatement`), and the map the device got carries the device's default class `SQLDevice.SQLUserOperator` - so the first assertion cannot pass by the default never having been applied at all. |
| `CreateStatementTagRerunTest.TestADeprecatedEnforcedTagOnATableRuleIsRewrittenOnTheRuleItself` | A table whose row constraint and transition constraint are both written `tags { Storage.Enforced = "false" }`: each live constraint carries `DAE.Enforced = "True"` and no `Storage.Enforced`, each is policed by the engine, and the create script the catalog emits for the table says the same for the row constraint. |

**Both were measured red and green on 2026-12-13.** With the two compiler edits reverted (the default written back into the map, and `GetEnforced` handed the statement's collection) the cases fail with exactly the defect - `Expected: null / But was: <ClassDefinition>` and `Expected: "True" / But was: <string.Empty>` - and with the edits in place they pass.

No other test was added. No known-defects row either: the five sibling fixes in this family all took migration-note entries and no `K` row, and `docs/modernization-plan/known-defects.md` has none about statements being edited. No architecture text: `docs/architecture/sessions-processes-plans.md` is the page that would own the rule and is at 1,491 of its 1,500-word cap, so the rule lives in the code comments and in the migration notes.

## What a reviewer should look at first

- **The transition-constraint half of the arm-two test asserts behaviour that did not change.** It is there because the fix is literally "make the row constraint read like the transition constraint", so the pair is the comparison the fix is measured against; a reviewer who holds to one test per behaviour may want it cut. It costs one extra constraint in one `create table`.
- **`Does.Not.Contain("Storage.Enforced")` is asserted over the whole emitted script** for that one table. Correct today, and it would read as a false failure if that script ever carried an unrelated object with the tag.
- **That script assertion reads `Script()`, which emits `EmitMode.ForCopy`.** What a catalog rebuild actually replays for a row constraint is the `ForStorage` emission, which `TableVar.EmitTableVarStatement` leaves out of the table statement (a table-variable constraint is always `IsPersistent`) and emits as its own `alter table ... create constraint`. Both routes go through `RowConstraint.EmitDefinition`, which copies the constraint's own metadata, so the tag is the same either way - **read from the code, not asserted by a test.**
- **Arm one's user-visible consequence, the refused right, is not reproduced.** Only the statement edit is. Reaching the refusal needs a second user holding the device's `Alter` right and not `System.HostImplementation`; the test's own remarks say so. If a reviewer judges that worth the setup it is a tidy addition rather than a correction.
- **Arm one's regression cover is broad but incidental.** Every SQL device registers dozens of operator maps with a `Storage.TranslationString` tag and no `class` clause through `RegisterSystemObjectMaps`, so the device golden fixtures and every coverage script that creates a SQL device already walk the fixed path. The new fixture's own cost is one more in-process server with `MSSQLDevice` registered; its single case took 890 ms.
- **The new fixture derives from `InProcessTestFixture` and does not use the per-test `Process` the base gives it**, working instead on a session of its own with `MSSQLDevice` current - the same shape as `DeviceColumnTypeMappingTests`, for the same reason: a device's name is qualified with the current library, and the D4 class the definition names does not exist until that library is registered.

## Migration notes

Two entries, in the same commit, each with a `Look for` cell and a `tools/docs-migration-notes/pages.tsv` line:

- `docs/migration-notes/d4-language/prepared-plans-and-the-plan-cache.md` - arm one: a re-compiled `alter device` plan is no longer refused for a right the statement never asked for. The entry says plainly that this was read from the code and that what a test pins is the statement edit, not the refusal.
- `docs/migration-notes/d4-language/printed-and-scripted-d4.md` - arm two, **as a row of its own rather than an addition to the existing tag-rewrite row.** That is the decision the ticket asked be made and named: the existing row already claims "the compiler still rewrites those tags to their `DAE.` spellings on the object it creates", which for a row constraint was not true; arm two makes it true and brings a user-visible difference of its own (the emitted script's tag spelling, and the stored-script-versus-source rebuild difference that follows). Folding that into a row that is already one of the longest in the record would bury it. A reviewer who disagrees should fold it in, not leave both.

`python tools/docs-migration-notes/check_notes.py` reports 348 entries on 34 pages, 0 errors. `python tools/docs-size-check/check_size.py` reports 63 files, 0 over the limit.

## What was run

`dotnet build Dataphor.slnx` - 0 errors. Then, targeted only (the project's fix-and-implement rule), every run on binaries built with the fix in place:

```
dotnet test tests/DAE.Server.Tests --filter "Name=DeviceOperatorMapDefaultClassTest|Name=CreateStatementTagRerunTest"
dotnet test tests/DAE.Server.Tests --filter "Name=Constraints|Name=Devices|Name=DeferredConstraintChecking|Name=DeferredConstraintsWithKeys|Name=DeviceClassAttributeRerunTest|Name=HeldPlanStalenessTest"
dotnet test tests/DAE.Server.Tests --filter "Name=MSSQLDeviceTranslationGoldenTests|Name=PGSQLDeviceTranslationGoldenTests|Name=DeviceColumnTypeMappingTests|Name=DeviceClassAttributeRollbackTest|Name=DeviceClassAttributeNameErrorTest"
```

7, 14 and 89 cases, 0 failures. No regression run and no part command: that is review's, one ring wider. The neighbours worth widening to are the other `C(?!a)` fixtures around `CreateStatementTagRerunTest`, the `D` device fixtures, the remaining constraint coverage scripts (`ForeignSuperKeysAndConstantReferences`, `KeyAffectingUpdate`) and `DeviceCoverageCorpus`.

## No new tickets

Nothing was deferred and nothing was filed. `Compiler.CompileIndexerExpression` (`:13060`) still writes a resolved `by` clause into the indexer expression it was handed; that is deliberate and out of scope here, and `debt-compiling-a-statement-must-not-change-the-statement` - which waits on this ticket and is in `implement/` at sequence 3 - exempts it and puts the `NOTE:` at that site.
