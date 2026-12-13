description: A table kept in Dataphor's own memory can be told which of its uniqueness rules or sort orders the rows should be physically kept in. Where what it names spans more than one column, or sorts a column in an unusual way, the table misbehaves: inserting one row can stop with an internal error that names nothing, a search for a row the table holds can answer nothing at all, and a row the table should accept can be refused as a duplicate.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Runtime.Data/LocalTable.cs, src/engine/DAE/Runtime/ValueManager.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Runtime/RuntimeException.resx, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/architecture/devices.md, docs/migration-notes/d4-language.md, docs/migration-notes/extensions-engine.md, docs/modernization-plan/known-defects.md
difficulty: hard
repro: verified
----
## What is wrong

A table on the in-memory device (`System.Temp`, or any device of class `System.MemoryDevice`) may say which of its keys or orders the rows should be physically kept in, with the tag `DAE.IsClustered` (or its deprecated alias `Storage.IsClustered`). `docs/reference/tags.md` documents the tag as applicable to keys **and** orders, with no restriction on how many columns they name and nothing said about sorts, so every declaration below is legal and is meant to work.

Each of them misbehaves. Measured 2026-12-13 on `modernization` at `3d54af91`, through an in-process engine with no database server (`artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copy of the layout's `Libraries`).

| # | Declaration (all `in System.Temp`) | What was run | What happened |
|---|---|---|---|
| 1 | `{ A : Integer, B : Integer, key { A, B } tags { DAE.IsClustered = "true" }, key { B } }` | `insert table { row { 1 A, 2 B } } into T` | *Exceptions occurred while attempting to validate insert transition for constraint "KeyB" defined on table "General.T"*, caused by *Index was outside the bounds of the array* |
| 1 | the same table | `cursor(T order by { B })` | *Runtime error: Index was outside the bounds of the array* |
| 2 | `{ A : Integer, B : Integer, key { A }, key { B }, order { A, B } tags { DAE.IsClustered = "true" } }` | `insert table { row { 1 A, 2 B } } into U` | the same two failures as #1 |
| 3 | `{ A : Integer, B : Integer, key { A }, order { B } tags { DAE.IsClustered = "true" } }` | two rows sharing a `B` value | the second insert fails with *Internal Index Error: "Duplicate key violation."*, although no key of the table forbids it |
| 4 | the same table as #3, holding `(1,30), (2,20), (3,10)` | `Count(W where A = 1)`, `= 2`, `= 3` | **0 rows each**, with no error, while `Count(W) = 3` and `Count(W where B = 20) = 1`. `GetRestrictionAlgorithm('W where A = 2')` answers `SeekTable` |
| 5 | `{ A : String, B : Integer, key { A }, order { A sort CompareText(left.value, right.value) } tags { DAE.IsClustered = "true" } }` | insert `('a', 1)` then `('A', 2)` | the second is refused: *The table X already has a row with A "A"*. Without the clustered tag on the order, both rows insert |

`create table` succeeds in every case, and so does `IsSupported('System.Temp', 'select T order by { B }')` for #1 - the device says it can read the table in that order. The insert in #1 and #2 fails because checking the second key is itself a read of the table in that key's order, so it meets the same fault; neither message names the table, the key, the order or anything a reader could act on.

Rows 4 and 5 are the two worst, because they are not errors. In #4 a restriction by the table's own key finds nothing for every row the table holds; in #5 a row the table's key permits is refused as a duplicate. Both are silent wrong answers.

Nothing in `libraries/`, `samples/` or `tests/` declares `DAE.IsClustered` at all (grepped 2026-12-13 over `*.d4` and `*.d4l`), so no shipped library or sample is affected: this is reachable only by an application that uses the tag.

## Why: three derivations of one fact, and a rule none of them states

Four separate pieces of code each work out, independently, which trees the in-memory device keeps for a table and what they are keyed on. They do not agree.

1. **`NativeTable.Create`** (`src/engine/DAE/Runtime.Data/NativeTable.cs`) builds the trees. The clustered tree is keyed on `manager.FindClusteringOrder(TableVar)`. Then a non-clustered tree is built for each key that tells any two rows apart - *unless* `manager.OrderIncludesKey(ClusteredIndex.Key, nonClusteredKey)` - and one for each declared order, keyed on `AccessPathOrder`.
2. **`MemoryDevice.ChooseAccessPath`** decides which ordered scans the device offers. It walks the same keys and orders and applies **no** tree-existence condition at all.
3. **`MemoryDevice.InternalPrepare`**, the `BaseTableVarNode` arm, decides what order a *plain* scan of the table claims: `Compiler.OrderFromKey(Compiler.FindClusteringKey(...))`. `MemoryDevice.InternalExecute` then opens `scan.NativeTable.ClusteredIndex.Key`. `FindClusteringKey` ignores a tag on a declared order (it looks at keys only); `FindClusteringOrder`, which the tree is built from, returns the tagged order. So for #3, #4 and #5 the plan claims one order and the scan gives another.
4. **`LocalTable`** (`src/engine/DAE/Runtime.Data/LocalTable.cs`), the private buffer behind the catalog's virtual tables and the debugger's, re-derives its own key from `FindClusteringKey` and then writes out `NativeTable.IndexFor`'s tree lookup by hand - *backwards*: it asks `ClusteredIndex.Key.Equivalent(_key)` where `IndexFor` asks `key.Equivalent(ClusteredIndex.Key)`.

The rule they all have to respect is a property of the trees, and it is written down nowhere:

> **A tree can be read in an order only where that order is a *leading part* of the tree's own key.** Appending to a key cannot change where the first columns put a row, but a tree keyed `{ A, B }` says nothing about where the rows sit in `B` alone.

That is exactly the test `NativeTable.IndexFor` makes, through `Schema.Order.Equivalent` - `a.Equivalent(b)` is true when `a`'s columns are a leading part of `b`'s (`src/engine/DAE/Schema/TableVar.cs`, "Returns true if AOrder can be used to satisfy an ordering by this order").

Measured against that rule, each arm is one derivation disagreeing with another:

- **#1 and #2**: `OrderIncludesKey` is satisfied when the key's columns appear *anywhere* in the clustering order, not only at its front. With `key { A, B }` clustered and `key { B }` declared, no tree is built for `{ B }` - and the clustered tree cannot serve it either, because `{ B }` is not a leading part of `{ A, B }`. `ChooseAccessPath` offers `{ B }` anyway; `IndexFor` finds no tree, and its lookup of a missing one (`NonClusteredIndexes[IndexOf(key)]`, with `IndexOf` answering -1) is the bounds error.
- **#3**: `FindClusteringOrder` may return a declared order that is not unique, and `Create` keys the clustered tree on it verbatim. A tree's entries are keyed, so two rows sharing the ordered value collide.
- **#4 and #5**: derivation 3 claims an order the scan does not give. `Compiler.EnsureSearchableNode` inserts a sort or an ordered scan only where `searchOrder.Equivalent(sourceNode.Order)` is false, so a seek by `{ A }` is performed *directly on the clustered scan*, which is keyed on `{ B }` in #4 and on the case-insensitive `{ A }` in #5. In #4 the seek compares the wrong column and finds nothing; in #5 it compares the right column under the wrong comparison and finds a row that is not a duplicate.

One more thing falls out of the same seam and is waste rather than a defect: `Create` builds a non-clustered tree for a declared order the clustered tree already keeps in full (`key { A }` with `order { A }` gets a second tree keyed `{ A }`), because the dedup check looks only at the other non-clustered trees. **Removing that duplicate is what makes derivation 4 a crash**, so the two have to be settled together - see *Interlocks* below.

## The fix: one derivation, called by everyone who needs the answer

The condition in `Create` is not the fix worth having. The fix is **one** derivation of "the access paths a table of this table variable keeps", so that a tree the device names always exists:

```csharp
// NativeTable
/// <summary>The orders the trees of a table of the given table variable are keyed on: the clustered tree's first,
/// then one for each key and declared order no earlier tree can be read in.</summary>
public static List<Schema.Order> AccessPaths(IValueManager manager, Schema.TableVar tableVar)
```

- The **clustered** path is `AccessPathOrder(manager, clusteringKeyOrder, manager.FindClusteringOrder(tableVar))`, where `clusteringKeyOrder` is the order of the table's clustering *key*. That completes a clustering order that is not unique (#3), and leaves the ordinary case untouched: without the tag, `FindClusteringOrder` *is* `OrderFromKey(FindClusteringKey(...))`, so the completion adds nothing. Where `AccessPathOrder` answers null - the declared clustered order sorts a clustering-key column under a different comparison, which is #5 - the clustered path is `clusteringKeyOrder` itself: a clustered tree whose key is not unique cannot hold the table's rows, so the tag's physical ordering is given up and the declared order simply is not an access path (the engine sorts for it, as it does for any order no tree keeps).
- Each **key** that tells any two rows apart (not sparse, enforced) offers its own order; every other key and every declared order offers `AccessPathOrder` of it. Unchanged from today.
- A candidate is **kept only where no path already in the list can be read in it** - `candidate.Equivalent(existing)`, the same test `IndexFor` makes, against the clustered path as well as the non-clustered ones. That one predicate replaces the `OrderIncludesKey` condition (#1, #2) and `EnsureNonClusteredIndex`'s own `NonClusteredIndexes.Contains`, and it drops the duplicate tree.

Then: `NativeTable.Create` builds the clustered tree on the first path and a non-clustered tree on each of the rest; `MemoryDevice.ChooseAccessPath` offers exactly those paths, in that order, through the existing `TakeAccessPath`; and `MemoryDevice.InternalPrepare`'s `BaseTableVarNode` arm claims the **first** path instead of re-deriving from `FindClusteringKey` (#4, #5).

The device cannot ask the table itself for this, because it chooses at compile time while the `NativeTable` is built when the table is first touched - which is why the derivation is a function of the table variable rather than a question put to the table.

Two smaller things settle with it:

- `NativeTable.IndexFor` answers a missing tree with an array bounds error. Whatever the caller did wrong, it should say which table and which order, under a code of its own.
- `LocalTable` should ask `IndexFor`, and take its key from this derivation.

## Interlocks and traps

- **`LocalTable.InternalOpen` must be fixed in the same change, not after it.** Its hand-written lookup tests `ClusteredIndex.Key.Equivalent(_key)`, which is the prefix test the wrong way round, so for a table whose clustering order is `{ A, C }` and whose key is `{ A }` it falls through to `NonClusteredIndexes[{ A }]`. That works today *only* because of the duplicate tree this ticket removes. Point it at `IndexFor` and the ordering is both correct and stated in one place. Its callers are the catalog virtual tables (`Runtime.Instructions/CatalogNodes.cs`) and the debugger's (`Debug/DebugNodes.cs`), whose table variables are built in code with a single key and no orders, so nothing reaches the bad shape today - but it is a crash the moment one does, not a tripwire.
- **`IValueManager` needs the clustering key.** The derivation needs the clustering *key*'s order and `IValueManager` offers only `FindClusteringOrder`. Add `Schema.Key FindClusteringKey(Schema.TableVar)` beside it (one line over `Compiler.FindClusteringKey`, the way `FindClusteringOrder` is). `ValueManager` is the only implementation anywhere in the tree, `legacy/` included (grepped 2026-12-13), so this is safe in-tree; it is a public interface an extension could implement, so it owes a migration note. The alternative - re-deriving the clustering key inside `Runtime.Data` from `tableVar.Keys` - is the duplication this ticket exists to remove, so do not take it.
- **Call `FindClusteringOrder` and `FindClusteringKey` once each per derivation.** Both build their answer afresh and number it from the catalog's identifier generator, so asking per candidate spends one of the catalog's object identifiers on every compile. `AccessPathOrder`'s two overloads and the remarks on `MemoryDevice.TakeAccessPath` already say this; keep it true.
- **`AccessPathOrder`'s completion basis moves from the clustering order to the clustering key.** That is what the `NOTE:` above `NativeTable.AccessPathOrder` says should happen "where the two derivations become one", and it matches `Compiler.EnsureOrderUnique`, which completes a partial order with the clustering key. For every table in this tree the two are the same order, so nothing changes but the tagged shapes. Delete that NOTE when the change lands - it names this ticket as the thing to settle first.
- **Leave the `DEBUG`-only `MemoryDevice.AssertAddressableFromARow` in place.** It calls `IndexFor`, so in a Debug build the new named error is what arms #1 and #2 raise, before the scan opens.
- **Do not decide `bug-sorting-by-an-unenforced-key-column-fails`** (in `tickets/fix/`) along the way. It is about whether `Compiler.IsOrderUnique` may trust a key tagged `DAE.Enforced = "false"`, at a different site (`Compiler.cs`, `Runtime.Data/OrderTables.cs`). This ticket needs no uniqueness judgement of its own: it completes the clustering order with the clustering key and accepts the result, which is what happens today for a table whose only key is unenforced.
- `debt-memory-device-transaction-isolation` (in `tickets/backlog/`) names the same two files but is about what one session sees of another's open transaction. Nothing here touches it.

## Tests

The reproduction belongs in the coverage script that already owns this subject, `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4` (manifest entry `Orders` in `tests/DAE.Server.Tests/coverage-manifest.json`) - a D4 script through the in-process engine harness, which is the lowest layer that shows any of it. Its existing blocks are the reproduction of `bug-a-memory-table-order-index-uses-a-random-key` (K50) and must keep passing unchanged; append the shapes of the five arms:

- The two declarations that cannot take a row (#1, #2): `CheckSupported` for the inner key's order, the insert, and `TestSearchable('T order by { B }', 'T browse by { B }')` so the sequence is held against the engine's own answer as the script's other blocks are.
- A clustered declared order that is not unique (#3): two rows sharing the ordered value both insert, and an ordered read gives a stated sequence.
- A restriction by the key of a table whose clustered order is a declared order (#4): `CheckCount('W where A = 2', 1)` is the whole case, and it fails today.
- A clustered declared order whose column carries a non-default sort (#5): both of `('a', ...)` and `('A', ...)` insert.
- The declared order the clustered tree already keeps (`key { A }` with `order { A }`), which must still read correctly now that no second tree is built for it.

Never edit an expected value in an existing D4 test script to make it pass. A coverage script runs from the layout, so `dotnet build Dataphor.slnx` after editing the `.d4` or the run uses the previous copy.

**Build first** (`dotnet build Dataphor.slnx`), then the targeted set for this stage - the script this ticket changes and the fixtures and scripts that cover the files it touches:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Sorts|Name=ScanTable|Name=Browse|Name=Tables|Name=SystemCatalog|FullyQualifiedName~MemoryDeviceConcurrencyTest"
```

`Name=SystemCatalog` is there for the `LocalTable` change, which the catalog's virtual tables are the only live users of. Leave the wider ring (`DML`, `TableIndexer`, `NodeOptimization`, `TestSargabilityWithConversion`, `SessionTables`, `SessionAndProcessScopedTables`, `CreateTableFrom`, `SystemCatalogOperators`, `LibraryCoverage`, the `Debug*` scripts) to review, and name in the handoff what you ran.

## Documentation

- **Known defects**: add a row to `docs/modernization-plan/known-defects.md` as K58, citing K50 as the sibling fix in the same code.
- **Architecture**: the invariant above - *the memory device may advertise only an access path some tree of the table can actually be read in*, and the one derivation that keeps it true - belongs in the architecture set. `docs/architecture/devices.md` measured 1,452 of its 1,500 words on 2026-12-13, so put it on a child page of its own, `docs/architecture/devices/the-memory-device.md`, and link it from `devices.md` the way the PostgreSQL device's page is linked ("**The PostgreSQL device has a page of its own.**"). Run `python tools/docs-size-check/check_size.py` afterwards.
- **Migration notes**: an application can notice all five arms, so `docs/migration-notes/d4-language.md` owes an entry - as it did for K50, whose entry is the model for this one. **That page measured exactly 4,000 of its 4,000 words on 2026-12-13**, so it has to be split first: move one subject's entries to a child page under `docs/migration-notes/d4-language/` by the method `tools/docs-migration-notes/README.md` records (rewrite the links inside the moved entries for the child's folder, link the child from the parent and from both indexes, move their `pages.tsv` lines, re-key any entry the link rewrite changed), rather than cutting an entry down to fit. A second entry goes on `docs/migration-notes/extensions-engine.md` for the new `IValueManager.FindClusteringKey` member, `NativeTable.AccessPaths`, and `AccessPathOrder` completing with the clustering key instead of the clustering order. Add the `pages.tsv` lines and run `python tools/docs-migration-notes/check_notes.py`.
- `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` after the doc edits, as CI runs it.

## TODO

Phase 1 - one derivation

- Add `Schema.Key FindClusteringKey(Schema.TableVar)` to `IValueManager` and implement it on `ValueManager` over `Compiler.FindClusteringKey`.
- Add `NativeTable.AccessPaths(IValueManager, Schema.TableVar)` as described above, with the prefix predicate (`candidate.Equivalent(existing)`) as its only dedup rule, and one call each to `FindClusteringOrder` and `FindClusteringKey`.
- Change `AccessPathOrder`'s completion basis to the clustering key's order; delete the `NOTE:` that defers this to this ticket, and say in its remarks what the new basis is and why it matches `Compiler.EnsureOrderUnique`.
- Rewrite `NativeTable.Create` over `AccessPaths`: first path clustered, the rest non-clustered. `EnsureNonClusteredIndex`'s dedup becomes the derivation's.
- Rewrite `MemoryDevice.ChooseAccessPath` over `AccessPaths`, keeping `TakeAccessPath` and the forwards/backwards probe as they are.
- Point `MemoryDevice.InternalPrepare`'s `BaseTableVarNode` arm at the first path instead of `Compiler.OrderFromKey(Compiler.FindClusteringKey(...))`.

Phase 2 - the named error, and the fourth derivation

- Give `IndexFor` a `RuntimeException` code of its own (104199 is the next free; add the enum member with its doc comment and the `.resx` entry) naming the table variable and the order, and raise it instead of indexing the list with -1.
- `LocalTable.InternalOpen` calls `NativeTable.IndexFor`; `LocalTable`'s `_key` comes from `AccessPaths`' first path. Delete the hand-written clustered/non-clustered pair.

Phase 3 - tests

- Append the five arms to `Orders.d4` and widen its `coverage-manifest.json` note to say what the script now covers.
- `dotnet build Dataphor.slnx`, then the targeted filter above. A build error is never left for CI.

Phase 4 - documentation

- K58 in `docs/modernization-plan/known-defects.md`.
- `docs/architecture/devices/the-memory-device.md`, linked from `docs/architecture/devices.md`.
- Split `docs/migration-notes/d4-language.md`, then add its entry; add the `extensions-engine.md` entry; add both `pages.tsv` lines.
- Run `check_size.py`, `check_notes.py` and `check_links.py`.

Phase 5 - handoff

- Say in the review handoff which arms the coverage script now covers, which filters were run, and that `bug-altering-a-memory-table-leaves-its-indexes-behind` is the remaining arm of the same invariant (filed separately, and chained after this one).
