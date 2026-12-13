description: Dataphor ships a handful of built-in queries that report what identifies a row of a table, what sequences it can be read in, and how it is related to other tables. Asked about a query's result rather than about a stored table, several of them now fail with an internal error that names nothing, where they used to answer. A recent change to how the engine numbers these things is what broke it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/ExtendNode.cs, src/engine/DAE/Runtime.Instructions/CatalogNodes.cs, src/engine/DAE/Schema/TableVar.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Server/ServerProcess.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/SystemCatalogOperators.d4, docs/migration-notes/extensions-engine.md, docs/migration-notes/d4-language.md
repro: verified
difficulty: medium
----
## What is wrong

The engine ships a family of operators, declared in `src/engine/DAE/Schema/SystemCatalog.d4` and implemented in `src/engine/DAE/Runtime.Instructions/CatalogNodes.cs`, that answer as a table what the catalog holds about a given table: `Keys` and `KeyColumns` (what identifies a row), `Orders` and `OrderColumns` (what sequences it can be read in), `References` and `ReferenceColumns` (how it relates to other tables). Each takes an expression, not a name, so each can be asked about a query's result and not only about a stored table.

Six of them now fail with

```
Internal Index Error: "Duplicate key violation."
```

Measured on 2026-12-13 at HEAD of `modernization` (`e903e1a8`), through an in-process engine with no database server (`dataphor d4 eval --in-process`). Setup: `create table TM { A : Byte, U : Byte, key { A }, key { U } }`, `create table TQ { A : Byte, B : Byte, key { A, B } }`, `create table T2 in System.Temp { A : Byte, B : Byte, key { A }, order { B }, order { A, B } }`, plus a child table with two references to a parent and a view over it (`create view VC TC where K > 0`).

| What was run | Result at HEAD |
|---|---|
| `Keys(TM)` | two rows, identifiers `2526` and `2527` |
| `Keys(TM where A > 0)` | fails |
| `Keys(TM over { A, U })` | fails |
| `Keys(TM add { 1 X })` | fails |
| `Keys(TM rename { A AA, U UU })` | two rows - the rename node numbers its own keys |
| `KeyColumns(TQ where A > 0)` | fails, with **one** key of two columns |
| `Orders(T2 where A > 0)` | fails |
| `OrderColumns(T2 where A > 0)` | fails |
| `References(VC)` | fails |
| `ReferenceColumns(VC)` | fails |
| `References(TC)` | two rows - a stored table's references are numbered |

The fix ticket that preceded this one recorded two of these arms (`Keys` and `Orders` over a restriction). Measuring the rest found four more: `KeyColumns`, `OrderColumns`, and `References`/`ReferenceColumns` over a view. The `KeyColumns` arm is the widest: it fails on a derived table variable with **one** key, as long as that key has two columns.

## Why

Each of these nodes builds a result table variable identified by the catalog identifier of the thing it reports - `Keys` and `Orders` on `ID`, `KeyColumns` on `{ Key_ID, Column_ID }`, `OrderColumns` on `{ Order_ID, Sequence }`, `ReferenceColumns` on `{ Reference_ID, Sequence }` - and then inserts one row per key, order, reference or column. When the argument is a *derived* table variable (anything but a stored table), the things being reported carry `Schema.Object.UnassignedID`, which is `0`, so every row carries the same identifier and the second insert is a duplicate.

Three places leave them unnumbered:

- `TableNode.CopyKey` and `TableNode.CopyOrder` (`src/engine/DAE/Runtime.Instructions/TableNode.cs:261` and `:363`), which is how a restriction, a projection, a join, an order, a quota, an adorn and the rest inherit the keys and orders of their source.
- `ExtendNode`'s key products (`src/engine/DAE/Runtime.Instructions/ExtendNode.cs:174` and `:208`), which build the keys of an extension and add them straight to `TableVar.Keys`.
- `Schema.TableVar.CopyReferences` (`src/engine/DAE/Schema/TableVar.cs:3166` and `:3185`), which copies the references inferred from a view's expression onto the view.

A derived table variable's **columns** are also unnumbered, by a decision recorded at `Schema.TableVarColumn.Inherit(int)`, and that is why the `KeyColumns` arm fails with a single key: `Column_ID` is `0` for every column of such a table variable.

This is a regression of the modernization, not a 3.1 defect. `engine-object-id-keys-and-orders` (landed; `tickets/complete/engine-object-id-keys-and-orders.md`, commits `4373e068` and `29d5646e`) replaced a process-wide identifier counter with one owned by the engine, under the rule *a key or an order constructed where a `Plan` or a `Program` is in scope takes its identifier from that engine; everywhere else it gets none.* `CopyKey`, `CopyOrder` and `ExtendNode`'s products were put on the "none" side, with notes saying the result table variable is an artefact of the compile that never enters the catalog and that no plan is in reach. Before that, `new Schema.Key()` drew from the process-wide counter, so these copies happened to be distinct and these operators happened to work.

Both halves of the note are true, and neither is the point. What the note did not account for is that a compile artefact's identifier is still *reported*, by this family of operators, and that the result is identified by it.

## What the fix is, and why this one

**Number them.** Every *other* node that builds a key or an order for its own result table variable already allocates from `plan.GetNextObjectID()` - the join, project, quota, rename, union, difference, explode, aggregate, order and list nodes all do, and so do the catalog nodes in this very file (grep `new Schema.Key(plan.GetNextObjectID())` under `src/engine/DAE/Runtime.Instructions/`). `TableNode.CopyKey`, `TableNode.CopyOrder` and `ExtendNode`'s key products are the only exceptions, and a plan is in scope at every one of their callers but one. So this is a consistency repair inside the landed rule, not a departure from it: these methods do have a plan in reach, it was simply not in their signature - which is the same reason `Schema.TableVar.CopyTableVar` and `TableNode.CopySourceReference` already take one.

The alternative the fix ticket weighed - stop identifying these results by an identifier and use the reported `Name` instead - **cannot work**, and measuring `KeyColumns` is what settles it. `KeyColumns`'s heading is `{ Key_ID, Column_ID, Column_Name }`: it carries no key *name*, so with every derived key on `0` there is no column combination in that heading that distinguishes its rows. Fixing it that way would mean adding a column to the operator's result, which is a D4 signature change and off limits without a decision ticket. Numbering the keys is what makes `KeyColumns` addressable at all.

One piece of the result keys does still have to change, because columns stay unnumbered: **`KeyColumnsNode` identifies its result by `{ Key_ID, Column_Name }` rather than `{ Key_ID, Column_ID }`.** Within one key a column name identifies the column, and nothing is lost by dropping `Column_ID` from the key: `KeyColumns` has no `Sequence` column, so the order of the columns *within* a key was never conveyed by this result in the first place - `Column_ID` ordered the rows by the table's declaration order, not by the key's. `Column_ID` stays in the heading and is still reported. What a reader sees differ is the row order of `KeyColumns`, which becomes alphabetical within each key instead of declaration order.

### Checked and not part of this

- The other identifier-keyed catalog operators do not reproduce: `ColumnDefaults`, `ColumnConstraints`, `ColumnEventHandlers`, `Constraints` and `EventHandlers` all answer nothing for a derived table variable, because `TableVarColumn.InternalCopy` carries no default, constraint or handler onto an inherited column (measured: each answered zero rows over `T5 where A > 0`).
- `TableColumns` reports a column's `ID`, which is `0` for a derived table variable, but identifies its result by `Sequence`, so it answers; the meaningless identifier it reports is the documented consequence of leaving derived columns unnumbered, not this bug.
- `References` over a plain derived expression (`References(TC where K > 0)`) answers nothing, because reference derivation is gated on an elaborable cursor context (`RestrictNode.cs:610`) and the contexts pushed inside a block are not. The numbered path (`TableNode.CopySourceReference`) is what relational nodes use when it does run. Only the view path is unnumbered, and that is the arm measured above.
- `Schema.TableVarColumns.SuperKey`, `Intersect`, `Difference` and `Union` return computed keys that are never added to a table variable, and the two `Key(UnassignedID)` sites further down `TableVar.cs` are inside a disabled block. Leave all of them.

## What it costs, and what moves

Every relational node now spends one catalog identifier per inherited key, one per inherited order, and one for its own clustering order, where before it spent none. That is bounded by the shape of the query, not by the data. The engine's start-up compiles relational expressions itself, so **the identifiers of an engine's built-in objects move again** - the same consequence `engine-object-id-keys-and-orders` recorded, and the migration note already says a catalog store written by an earlier build of 4.0 has to be rebuilt from its scripts, so that needs no new row. Baseline for a before/after: at HEAD, on a fresh instance directory, the first key of the first two-key table created in `System.Temp` after engine start is numbered `2291`. Measure the new figure and put it in the handoff.

The identifier generator's own remarks (`src/engine/DAE/Schema/ObjectIDGenerator.cs`) carry the exhaustion tripwire and its order-of-magnitude estimate, and `bug-object-id-counter-is-process-wide` weighs it. This change raises consumption per statement; re-read that estimate and say in the handoff whether it still holds, rather than re-filing it.

**Do not number a key or an order that is discarded.** The landed review deliberately moved two sites to `UnassignedID` because they built a probe that was thrown away (`MemoryDevice.InternalPrepare`, `OrderNodes.cs:911`); leave those alone. The same care applies inside `ExtendNode`: `KeyProduct` is called once per column of the source key and its earlier results are discarded, so the identifier should be spent on the keys that actually land on `TableVar.Keys` and not on the intermediate products. `Schema.Key.ID` has no setter, so the landing loop has to construct the key it adds; `Schema.Key(int, TableVarColumn[])` is the constructor for it.

## What a custom C# extension notices

Two migration-note entries, both in the same commit as the change (`tools/docs-migration-notes/README.md` has the rule; run `python tools/docs-migration-notes/check_notes.py` afterwards):

- `docs/migration-notes/extensions-engine.md` - the protected `TableNode` helpers `CopyKey`, `CopyKeys`, `CopyPreservedKeys`, `CopyOrder`, `CopyOrders` and `CopyPreservedOrders`, and the public `Schema.TableVar.CopyReferences`, take the plan as their first argument, for the same reason `Schema.TableVar.CopyTableVar` already does. `Look for`: those method names. `What to do`: pass the plan the node was given.
- `docs/migration-notes/d4-language.md` - `KeyColumns` identifies its result by `{ Key_ID, Column_Name }` rather than `{ Key_ID, Column_ID }`, so its default row order is alphabetical within each key; the heading is unchanged and `Column_ID` is still reported. `Look for`: `KeyColumns(`. `What to do`: nothing unless the application depended on the row order, in which case state the order it wants.

The existing `extensions-catalog.md` row about `Schema.Key`, `Schema.Order` and `CopyTableVar` already says a store from an earlier 4.0 build must be rebuilt, so the moving identifiers need no row of their own.

## Reproduction

`tests/libraries/TestFramework.Coverage.Scripts/Documents/SystemCatalogOperators.d4` already covers exactly these operators, asked about a catalog table, and is a `pass` script in `tests/DAE.Server.Tests/coverage-manifest.json` - so the reproduction belongs there and the manifest needs no change. The file's fourteen statements are bare `select`s; the reproduction should assert row counts as well, so that an operator that answers *something* but not one row per key still fails.

This shape was checked against HEAD: the assertions over the stored table all pass and the first derived one fails with the error above.

```
create table SCOKeys in System.Temp { A : Byte, B : Byte, U : Byte, key { A, B }, key { U }, order { B }, order { A, B } };

if Count(Keys(SCOKeys) over { Name }) <> 2 then
	raise Error("Keys of the table did not answer two keys.");

if Count(Keys(SCOKeys where A > 0) over { Name }) <> 2 then
	raise Error("Keys of a restriction did not answer two keys.");
```

Cover, at least: `Keys` over a restriction, a projection and an extension; `KeyColumns` over a restriction (three rows, for the two-column key and the one-column key); `Orders` and `OrderColumns` over a restriction (two orders, three rows); and `References` and `ReferenceColumns` over a view with two inherited references, which needs stored parent and child tables rather than `System.Temp` ones. `Count(X over { <the result's key columns> })` resolves on every one of these; plain `Count(X)` does not resolve over a heading with nilable columns, which several of these results have.

## TODO

- Give `TableNode.CopyKey`, `CopyKeys`, `CopyPreservedKeys`, `CopyOrder`, `CopyOrders` and `CopyPreservedOrders` a `Plan plan` first parameter, and allocate each copy's identifier from `plan.GetNextObjectID()`. Update every caller. Measured on a prototype: 18 files, 93 lines, all under `src/engine/DAE/Runtime.Instructions/` plus `Schema/TableVar.cs`, `Compiling/Compiler.cs` and `Server/ServerProcess.cs`.
- Leave `TableNode.InternalClone` (`TableNode.cs:622`) unnumbered - it is the one caller with no plan in reach, and the order it builds goes on the cloned node rather than into `TableVar.Orders`, so nothing reports it. Build it with `new Schema.Order(Schema.Object.UnassignedID, _order)` and say at the site why this one is the exception.
- Number `ExtendNode`'s key products, spending the identifier on the keys that land on `TableVar.Keys` rather than on the products `KeyProduct` discards. Replace the two notes at `ExtendNode.cs:170` and `:200`, which currently cite `TableNode.CopyKey` as the precedent for not numbering them.
- Give `Schema.TableVar.CopyReferences` a `Plan plan` first parameter and allocate from it. Three callers: `Compiler.cs:4742`, `Compiler.cs:4816` (which has a `localPlan`) and `ServerProcess.cs:1119`.
- Identify `KeyColumnsNode`'s result by `{ Key_ID, Column_Name }` (`CatalogNodes.cs:655`), with a comment saying that a derived table variable's columns carry no identifier so `Column_ID` cannot distinguish them.
- Replace the `NOTE:` above `TableNode.CopyKey` (`TableNode.cs:257`) with one that says what is now true, and check the remarks on `Schema.Object.UnassignedID` and on the `Schema.Key` and `Schema.Order` constructors for sentences this change falsifies.
- Add the reproduction to `SystemCatalogOperators.d4`.
- Add the two migration-note entries and run `python tools/docs-migration-notes/check_notes.py`.
- `dotnet build Dataphor.slnx`, then the targeted tests. The prototype was checked against `--filter "Name=SystemCatalogOperators|Name=SystemCatalog|Name=Orders|Name=Sorts|Name=JoinKeyInference|Name=References|Name=Views|Name=ViewDependencies|Name=SerializationViews|Name=SerializationReferences|Name=NodeOptimization|Name=TestProject|Name=SemiTables|Name=PlanCache"` (12 passed, 2 pre-existing known failures skipped, 1 m 20 s) and against `-- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.(Catalog|StoreRebuild|Schema)'"` (146 passed, 2 m 28 s - `StoreRebuildWorkflowTest` is the fixture that pins an engine numbering its built-in objects the same way on every start, so it is the one that matters most here). Run both, and name the filters in the handoff.

## Notes for whoever does it

- **`sed -i` destroys the line endings of these files.** The prototype's mechanical edit rewrote 40 files from CRLF to LF, which compiles and tests clean and is still a wrong diff. Make the edit with something that preserves each file's bytes, and check `git diff --stat` against `git diff --ignore-cr-at-eol --stat` before committing: the two should agree.
- Two open tickets quote lines this change edits, neither claiming the same defect. `debt-key-inference-drops-whether-a-key-is-policed` (backlog) changes `TableNode.CopyKey` to carry `Schema.Key.Enforced`; it is a different fact at the same site and rebases onto this trivially. `debt-a-seek-needs-a-condition-per-claimed-column` (backlog) quotes `Order = CopyOrder(SourceNode.Order)` from `RestrictNode.DetermineRestrictionAlgorithm` in its analysis.
- A prototype of exactly this change was built and measured, and every arm in the table above answered afterwards: `Keys(TM where A > 0)` two rows with distinct identifiers, `KeyColumns(TQ where A > 0)` two rows, `Orders(T2 where A > 0)` two rows, `OrderColumns(T2 where A > 0)` three rows, `References(VC)` and `ReferenceColumns(VC)` two rows each. The prototype did **not** include the `ExtendNode` arm, which was found afterwards; that one is reproduced at HEAD and its fix is inferred from the same mechanism rather than measured.
