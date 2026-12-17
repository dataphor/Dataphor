description: Removing one of a storage device's settings used to take it out of the saved definition while the running device kept using the old value; the statement that removes it is now refused, so the running server can never disagree with its catalog.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/DDLNodes.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Runtime/RuntimeException.resx, src/engine/DAE/Device.Catalog/CatalogDeviceSession.cs, tests/DAE.Server.Tests/DeviceClassAttributeDropTest.cs, tests/DAE.Server.Tests/DeviceClassAttributeNameErrorTest.cs, tests/DAE.Server.Tests/DeviceClassAttributeRerunTest.cs, docs/migration-notes/d4-language.md, docs/migration-notes/d4-language/comparing-and-ordering-values.md, docs/migration-notes/d4-transactions.md, docs/developers-guide/d4-catalog.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
Decided by the product's owner, 2026-12-17: **Option B — refuse the statement.** Dropping a class attribute from an object that has a live instance is refused with an error that names the attribute and says what to write instead. Options A (restore the class default by constructing a throwaway object) and C (document the stale value and keep it) were declined. Shipped in `ticket(implement): bug-dropped-class-attribute-stays-on-the-live-object` and reviewed here.

## What shipped

```
create device RowLimitDevice class "System.MemoryDevice";
alter device RowLimitDevice alter class { create "MaxRowCount" = "1" };
alter device RowLimitDevice alter class { drop "MaxRowCount" };
```

The third statement is now refused with new error 104240: *Class attribute "MaxRowCount" cannot be dropped from MemoryDevice "General.RowLimitDevice", because its settings are applied to the running object; set it to the value wanted with alter "MaxRowCount" = "&lt;value&gt;" instead.* Before the change the drop succeeded, the device scripted out with no row limit, and the next insert past the limit still failed with *Maximum physical row count (1) exceeded* - a setting the catalog no longer held, in force until the server was restarted.

- **`AlterNode.AlterClassDefinition(ClassDefinition, AlterClassDefinition, object instance)`** refuses the statement when `instance != null` and the alteration names any attribute to drop. The check is before the drop, alter and create loops, so a statement mixing a drop with creates or alters applies none of them.
- **New error code 104240**, `RuntimeException.Codes.ClassAttributeCannotBeDropped`, severity `Application` (the `params` constructor's default, the same as the neighbouring `UnimplementedAlterCommand`).
- **`AlterClassDefinitionInstruction`** no longer records the instance's properties for dropped attributes - a statement that reaches the alteration can no longer carry any.
- The three call sites that pass a live instance are all in `AlterDeviceNode.InternalExecute`: the device's own class definition, an altered device scalar-type map and an altered device operator map. Every other caller passes no instance, and a drop on one of those still removes the attribute and still reports *Class attribute "X" not found* (107164) for an unknown name.
- Docs: a migration-notes entry on `docs/migration-notes/d4-language.md`, an amendment to the existing 107164 row there and to the rolled-back-attribute row on `docs/migration-notes/d4-transactions.md`, and a sentence in `docs/developers-guide/d4-catalog.md`. `d4-language.md` was split a third time to make room: the two entries about comparing one value with another moved verbatim to `docs/migration-notes/d4-language/comparing-and-ordering-values.md` (parent 3,390 words, child 939 - both re-measured in review).

## Review findings

**Read first, then the handoff.** The implement-stage diff was read before its summary, as were every caller of the altered method, the undo path, and every docs page the change touches or should have touched.

**Found and fixed in this pass (three, all minor).**

- **The migration notes' page assignment was left stale, and the gate was red at HEAD.** The implement stage amended the rolled-back-attribute row's `Change` cell on `docs/migration-notes/d4-transactions.md` without re-keying its `tools/docs-migration-notes/pages.tsv` line, so `python tools/docs-migration-notes/check_notes.py` reported **2 errors** (`entry text has changed under key 37b374204d60; it is now 5b429ed8f881`) where the handoff claimed 0 - the gate cannot have been run after the last docs edit. Re-keyed `37b374204d60` → `5b429ed8f881`; the gate now reports 369 entries on 39 pages, 0 errors. CI's `docs.yml` would have caught this on the next push, so nothing is filed: the boundary check that catches the class already exists.
- **`TestADropMixedWithAnAlterAppliesNeither` did not pin what its docstring and the handoff said it pinned.** The claim was that a check placed after the alter loop fails this case. Measured by moving the refusal below the alter loop and rebuilding: **both cases still passed.** The statement's own implicit transaction undoes the already-applied alter through `AlterClassDefinitionInstruction`, so with per-statement transactions on the device and its definition read the same whichever side of the alter loop the refusal sits on - which also made the case a restatement of `DeviceClassAttributeRollbackTest.TestFailedAlterKeepsTheOldSettings`. Converted the case to run with `SetUseImplicitTransactions(false)`, where there is no instruction recorded and so no undo: re-measured both ways on 2026-12-17, **red** with the refusal below the alter loop and **green** with it before. The position of the check - the design choice this ticket made, and the guarantee the migration note states - is now the only thing the case can fail on, and the docstring says so and records the measurement. No test was added or cut beyond this conversion.
- **A comment line in `DeviceClassAttributeRerunTest` was left unwrapped** after the implement stage edited text into the middle of it, running well past the file's column. Rewrapped.

**Checked and deliberately left (each with its reason).**

- **The `instance as Schema.Object` fallback**, which the handoff flagged as the one piece nothing exercises. Confirmed unreachable from this repository: all three callers pass a `Schema.Device`, `Schema.DeviceScalarType` or `Schema.DeviceOperator`. Its `== null` arm repeats the type name as the object's name, rendering *MemoryDevice "MemoryDevice"*. Giving it a message of its own would add a resx entry nothing here can exercise, so it is kept and recorded as an **accepted-tradeoff `NOTE:` at the site** with its revisit condition (an engine caller passing an instance that is not a `Schema.Object`), so the next reviewer does not re-file it.
- **The wording of error 104240**, also flagged by the handoff. Read again: *"because its settings are applied to the running object"* binds `its` to the device named immediately before it, which is what is meant and is correct as written. It is also the decision's text verbatim and is the message verified by hand through the engine; changing it would churn a decided, verified artifact for nothing. Left as it is.
- **The example message in the new migration-notes entry** writes `MemoryDevice "D"` where the engine emits the library-qualified name (`General.RowLimitDevice`). `D` is the entry's own placeholder for the reader's device throughout, and the `Look for` cell matches on `104240` rather than on message text, so this is an illustration rather than an inaccuracy. Left as it is.
- **`AlterNode.AlterClassDefinition` is public, so a custom C# extension can notice the behaviour change,** and no entry was added to an extensions page. That matches the precedent set by the clone change to this same method (`bug-prepared-create-statement-executes-twice`), which added no extensions entry either: the D4-visible entry describes the whole of the change, the signature is unchanged, and the extensions pages carry signature and type changes.
- **The `d4-grammar.md` reference** was checked and is correctly untouched: `<alter attribute definition>` still admits `drop`, and the refusal is a run-time one, not a grammar change.

**Verified claims rather than taking them.** The handoff's other measurement - that reverting the clone at `AlterNode.AlterClassDefinition` turns the prepared-plan and loop cases red and leaves the plan-cache case green - was **re-measured here and holds exactly** (2 failed, 1 passed, with the clone reverted; 3 passed with it restored). The compatibility argument was re-checked independently: nothing in the engine, the libraries, the samples, the coverage scripts or the runtime image emits an `alter class` with a `drop` arm; the only `alter class` statements in the image are three `alter device System.Temp alter class { alter "MaxRowCount" = "-1" }` lines, which the refusal does not touch, and `DeviceException` code 114113 already tells a user to write `alter` rather than `drop`. The undo path was read in full: `AlterClassDefinitionInstruction.Undo` restores a cloned definition rather than applying the inverse alteration, so the refusal cannot fire on a rollback.

**Nothing filed as a ticket, and nothing parked as a tripwire beyond the one `NOTE:` above.** Every finding was either fixed in this pass or is a decided tradeoff recorded at its site; none named a class-level invariant or a latent defect that the existing boundary checks (the docs gates, CI) do not already cover.

## Tests and gates

Build: `dotnet build Dataphor.slnx`, 0 errors.

Review ring, run once over the implement stage's targeted set plus the neighbouring fixtures over catalog DDL and its undo - 153 passed in 3m45s:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~DeviceClassAttribute|FullyQualifiedName~EngineResourceTest|FullyQualifiedName~ConcurrentDDLTest|FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~CatalogRollbackSnapshotTest|Name=Devices|Name=SerializationDevices|Name=Types|Name=Operators|Name=SystemCatalog"
```

`ConcurrentDDLTest`, `CatalogStoreTest` and `CatalogRollbackSnapshotTest` are the neighbouring fixtures a regression in catalog DDL or its undo would show up in - the last of them alters a device's class definition inside a rolled-back transaction. The five coverage scripts cover the engine areas the diff touches; `EngineResourceTest` is the record of the message-table resource names, which the new `.resx` entry is read through. After the fixes above, only the fixtures covering them were rerun (`DeviceClassAttribute*` and `EngineResourceTest`, 15 passed): the engine change in this pass is a comment, so the wider ring's result still stands.

Docs gates, all green: `check_size.py` (69 files, 0 over), `check_notes.py` (369 entries on 39 pages, 0 errors - red before the re-key above), `check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage` (4,356 links, 0 errors), `check_d4.py` (1,094 class names, 0 errors), `check_quotes.py`, and `python -m unittest discover -s tools/docs-migration-notes` (8 tests).
