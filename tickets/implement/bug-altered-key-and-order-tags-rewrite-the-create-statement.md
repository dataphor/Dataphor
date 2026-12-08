description: A statement that creates a table can give named settings to the table's keys and its sort orders, and a statement that decorates a query can create a cross-reference with settings of its own. Changing one of those settings afterwards quietly rewrote the statement itself, so a program that runs the same statement a second time creates the wrong thing - and in the cross-reference case the second run fails outright.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/AdornNode.cs, tests/DAE.Server.Tests/CreateStatementTagRerunTest.cs, docs/migration-notes/d4-language/printed-and-scripted-d4.md
repro: verified
----
## What goes wrong

A D4 object can carry *tags* - named string settings written with the statement that creates it. Three places hand the object they build the **statement's own** tag collection instead of a copy, so object and statement share one collection; an alteration edits that collection in place and the edit lands in the create statement's parse tree. The statement then no longer says what it was written with, and anything that runs it again builds the object from the altered text.

This is the fourth and last known instance of a class three earlier tickets have each removed one case of. The root cause and the invariant are already settled and written down - see *What is already decided* below - so there is no design question left here: three sites assign a collection that has to be a copy.

### The three sites, each measured

All three were measured on 2026-12-07 against an in-process engine, through a statement plan the caller prepares and executes twice. That is the route a client and the Dataphor IDE take, and it is the layer that shows the defect: a loop re-registers the object the compiler already built, and the same text executed twice recompiles from text rather than from the edited tree.

**A table's key.** `CompileKeyDefinition` (`src/engine/DAE/Compiling/Compiler.cs:3208`), reached from a `key { ... } tags { ... }` in a create table or view, from `alter table ... create key`, and from an `adorn` clause's key definition.

```
plan = PrepareStatement("create table KeyTagRerunTable { ID : Integer, key { ID } tags { Frontend.Title = \"Own\" } };")
plan.Execute()
Execute("alter table KeyTagRerunTable { alter key { ID } alter tags { alter Frontend.Title = \"Altered\" } };")
Execute("drop table KeyTagRerunTable;")
plan.Execute()
```

The re-created table's key carries `Frontend.Title = "Altered"`, and the create script the catalog emits reads `key { .ID } tags { Frontend.Title = "Altered" }`. Both should read `"Own"`.

**A table's sort order.** `CompileOrderColumnDefinitions` (`:3445`), reached from an `order { ... } tags { ... }` in a create table or view, from `alter table ... create order`, and from an `adorn` clause's order definition. The same probe over `order { ID } tags { ... }`, altered with `alter order { ID } alter tags { ... }`, gives the same result.

**A reference an `adorn` creates** (`src/engine/DAE/Runtime.Instructions/AdornNode.cs:389`). This one was recorded as unmeasured by the previous pass; it is measured now, and it is **worse than the other two: the second execution fails outright** rather than quietly building the wrong thing. An `adorn` can create a reference and alter that same reference's tags in one clause, so both happen inside a single compile. The create hands the reference the clause's own tag collection; the alter then edits it, which removes the tag from the statement. On the next compile of the same tree the reference is built with no such tag and the alteration cannot find it:

```
Execute("create table AdornTarget { ID : Integer, key { ID } };")
Execute("create table AdornSource { ID : Integer, TID : Integer, key { ID } };")
plan = PrepareStatement("create view AdornProbeView AdornSource adorn { reference APRef { TID } references AdornTarget { ID } tags { Frontend.Title = \"Own\" }, alter reference APRef alter tags { drop Frontend.Title } };")
plan.Execute()          // succeeds
Execute("drop view AdornProbeView;")
plan.Execute()          // CompilerException: Tag "Frontend.Title" not found.
```

An `alter tags { create ... }` in the same position fails the same way from the other side, because adding a tag that is already there raises `DuplicateTagName` (`Tags.Add`, `src/engine/DAE/Language.D4/MetaData.cs:258`; `Tags.Remove`, `:447`, is the one that raises `TagNotFound`). An `alter tags { alter ... }` is idempotent and only leaves the statement misreporting itself.

### Why it is a shared collection

`Schema.Key(int, MetaData)` (`src/engine/DAE/Schema/TableVar.cs:1469`), `Schema.Order(int, MetaData)` (`:1159`) and `Schema.ReferenceBase(int, string, MetaData)` (`src/engine/DAE/Schema/Reference.cs:32`) each assign what they are given straight to `MetaData`. The alterations that land in the shared collection are `AlterNode.AlterMetaData` (`src/engine/DAE/Runtime.Instructions/DDLNodes.cs:1077`), reached for keys and orders from `AlterKeys` and `AlterOrders` (`:1177`, `:1224`) and for an adorn's reference from `AdornNode.DetermineDataType` itself. Present since the initial open-source commit; not a port consequence.

## The fix, and the one trap in it

Each site takes the same one-line change the eleven sites of `bug-altered-tags-rewrite-the-create-statement` took, with the same idiom:

```csharp
// Compiler.cs:3208
Schema.Key localKey = new Schema.Key(plan.GetObjectID(key.MetaData), key.MetaData == null ? null : key.MetaData.Copy());

// Compiler.cs:3445
Schema.Order order = new Schema.Order(plan.GetObjectID(metaData), metaData == null ? null : metaData.Copy());

// AdornNode.cs:389
Schema.Reference reference = new Schema.Reference(plan.GetObjectID(referenceDefinition.MetaData), referenceDefinition.ReferenceName, referenceDefinition.MetaData == null ? null : referenceDefinition.MetaData.Copy());
```

**The trap: the copy has to be taken after `GetObjectID`, not before.** `Plan.GetObjectID` calls `ObjectIDGenerator.Allocate(MetaData)`, which **removes** a `DAE.ObjectID` tag from the collection it is handed and returns its value (`src/engine/DAE/Schema/ObjectIDGenerator.cs:77`). That removal is the one edit of the statement the compiler is allowed to make - it is how a catalog rebuild script gives an object the identifier it had, and consuming it is why a re-executed create statement allocates a fresh identifier. Copying first and passing the copy to `GetObjectID` would leave the tag in the statement, and the next run of it would then try to give a second live object an identifier the first one already holds. C# evaluates arguments left to right, so written as above - `GetObjectID` first, `.Copy()` second - the copy is taken after the removal and the behaviour is the one it is today. The existing eleven sites are written the same way for the same reason.

These three changes, with nothing else, were applied and measured on 2026-12-07: all three arms above pass, and the regression set under *Testing* is green.

## What is already decided

**The invariant.** A catalog object owns its metadata and never shares it with the statement that created it. It is written down at `Schema.Object.MetaData` (`src/engine/DAE/Schema/Schema.cs:464`, with the reason the setter does not copy for you) and in `docs/architecture/catalog-and-store.md` ("Metadata and class definitions"), which already says the invariant is held "at the compiler's create sites". Keys, orders and an adorn's reference are create sites, so **no architecture page needs editing** - this change makes the existing text true rather than changing it.

**The repeated deprecation warning, which the fix ticket flagged as needing a decision, has already been decided and recorded.** `ProcessIsClusteredTag`, `GetEnforced` and `GetIsSparse` (`Compiler.cs:3193`, `:3163`, `:3178`) rewrite the deprecated spellings `Storage.IsClustered`, `Storage.Enforced` and `Storage.IsSparse` into their `DAE.*` forms by editing the collection they are handed, and warn once each. For a key those three are called on `localKey.MetaData` and for an order `ProcessIsClusteredTag` on `order.MetaData`, so today the rewrite edits the statement and the warning does not fire again on a second compile of it. After the fix the statement keeps the deprecated spelling, the object still ends up with the `DAE.*` one - so nothing an application reads out of the catalog changes - and the warning fires on every compile.

That exact tradeoff is already weighed and kept, in an accepted-tradeoff `NOTE:` above `GetEnforced` (`Compiler.cs:3157`, added by the review of `bug-altered-tags-rewrite-the-create-statement`). Its wording - "the collection they are handed, which at a create statement is now the object's copy rather than the statement's own tags" - is today an over-claim, because at the key and order sites it is still the statement's; this fix is what makes it accurate. **So do not route this to `blocked/` and do not add a second NOTE:** honour the one that is there, and leave its text alone.

## Testing

`tests/DAE.Server.Tests/CreateStatementTagRerunTest.cs` is the fixture for this behaviour and already holds the catalog-object arm; the three arms above belong beside it. Its class remarks explain why a prepared plan is the layer that shows the defect and a loop is not - worth reading before writing the cases. It derives from `DeviceClassAttributeFixture` for `CatalogObject<T>` (the live object as the catalog holds it) and `Script` (the create statement the catalog emits), and each arm should assert on both, as the existing case does. A key or order is found on the live `Schema.BaseTableVar` through its `Keys` and `Orders` collections; note that a declared order is completed with the clustering key's columns when it is not already unique (`EnsureOrderUnique`), so match an order by its leading columns rather than by equality.

The targeted set for this change, with the filters that ran it green against the fix on 2026-12-07:

- `--filter "FullyQualifiedName~CreateStatementTagRerunTest"` - the three new arms and the existing one.
- `--filter "FullyQualifiedName~FrontendDerivationGoldenTest|FullyQualifiedName~CatalogRollbackSnapshotTest|FullyQualifiedName~DeviceClassAttribute|FullyQualifiedName~ViewTagPrecedence|FullyQualifiedName~HeldPlanStaleness"` - 121 tests, 37 s. The golden derived forms are the regression check that matters: a key's and an order's tags reach form derivation, and `FrontendDerivationGoldenTest.EveryDerivedFormMatchesItsGolden` covers every page type of every derivable surface in the shipped libraries. **Read any difference rather than regenerating the goldens.** The other four fixtures are the siblings of this defect class.
- `--filter "FullyQualifiedName~Tables|FullyQualifiedName~Views|FullyQualifiedName~References|FullyQualifiedName~Derivation"` - the D4 coverage scripts for the three areas the diff touches, 48 passed and 3 skipped, 58 s.

## Migration note

The entry for this behaviour already exists and **has to be edited rather than added to**: the row beginning "A statement that creates a D4 object and gives it tags is no longer edited" in `docs/migration-notes/d4-language/printed-and-scripted-d4.md` (1,782 words of the 4,000 cap, measured 2026-12-07, so there is room). Three things in it are now wrong or incomplete:

- It says "Nor are the tags on a table's keys and its sort orders, which are still rewritten the same way." That sentence comes out, and the covered list gains a table's keys and its sort orders and a reference an `adorn` creates.
- Its deprecation-warning sentence names only "a constraint or a reference written with the deprecated tag `Storage.Enforced`". Keys now also keep `Storage.IsClustered` and `Storage.IsSparse`, and orders `Storage.IsClustered`, so the `Look for` cell gains those two tag names.
- The adorn arm is a different thing for a reader to look for, because it turns a silent wrong answer into a hard failure: say that an `adorn` which creates a reference with tags and then drops or creates one of them off that reference used to fail on the second execution of a prepared plan with `CompilerException` "Tag ... not found." (or "Duplicate tag name") and now does not.

Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` afterwards.

## Source hygiene

`src/engine/DAE/Compiling/Compiler.cs` and `src/engine/DAE/Runtime.Instructions/AdornNode.cs` have **no** byte-order mark; `tests/DAE.Server.Tests/CreateStatementTagRerunTest.cs` has one. All three are CRLF with tabs. A careless editor adds a BOM to the first two and that shows up as a whole-file diff.

## Expected behaviour

A statement that creates an object is unchanged by anything that happens to the object afterwards. Running that same statement again - from a prepared plan, from the plan cache, or from a script - creates the object with the key tags, order tags and reference tags the statement is written with, the create script the catalog emits says the same, and an `adorn` that creates and then alters a reference in one clause compiles the same way every time.

## TODO

- Copy the metadata at `Compiler.cs:3208` (`CompileKeyDefinition`), using the `== null ? null : .Copy()` idiom and keeping `plan.GetObjectID` as the first argument so the copy is taken after the `DAE.ObjectID` removal.
- Copy the metadata at `Compiler.cs:3445` (`CompileOrderColumnDefinitions`), the same way.
- Copy the metadata at `AdornNode.cs:389` (`AdornNode.DetermineDataType`), the same way.
- Add the key arm to `CreateStatementTagRerunTest`: prepare the create statement, execute, alter the key's tag, drop the table, execute again, and assert both the live key's tag and the emitted create script read the statement's own value.
- Add the order arm the same way, matching the order by its leading columns.
- Add the adorn-reference arm: it asserts that the second execution of the prepared plan *succeeds* and that the reference's tag is the one the clause's `drop` leaves it with. Give it a remark saying this arm is the one that failed outright, so a later reader does not mistake it for a duplicate of the other two.
- Consider one case pinning the accepted tradeoff above: a key written with `tags { Storage.IsClustered = "true" }`, compiled twice through a prepared plan, reports the deprecation warning both times while the live key still carries `DAE.IsClustered`. It is the behaviour change this ticket makes, the project's testing rule asks for a characterization test for one, and without it the next pass can "fix" the repeated warning back into a statement edit. Skip it only if it cannot be written without reaching past the public plan interface for `Messages`; say so in the handoff either way.
- Edit the existing migration-note row as set out above, then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Check off the keys-and-orders instance in `tickets/backlog/debt-compiling-a-statement-must-not-change-the-statement.md`, which indexes this class and names this ticket as the point fix. Leave its other three open instances alone - one of them, a row constraint's `Storage.Enforced` rewrite, was filed there by this ticket's fix stage and is deliberately *not* in scope here, because its fix is a different change (pass the constraint's collection, not a copy of the statement's).
- `dotnet build Dataphor.slnx`, then the three filtered test runs under *Testing*. Name the filters in the handoff.
