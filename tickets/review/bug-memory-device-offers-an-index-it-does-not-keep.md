description: A table kept in Dataphor's own memory can be told which of its uniqueness rules or sort orders the rows should be physically kept in. Where what it named spanned more than one column, or sorted a column in an unusual way, the table misbehaved - an insert could stop with an internal error, a search could find nothing, and a row the table should accept could be refused. Four pieces of code each worked the answer out for themselves and disagreed; they now read one derivation of it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/LocalTable.cs, src/engine/DAE/Runtime.Data/TableValue.cs, src/engine/DAE/Runtime/ValueManager.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Runtime/RuntimeException.resx, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/architecture/devices/the-memory-device.md, docs/migration-notes/d4-language/tables-in-memory.md, docs/migration-notes/extensions-engine.md, docs/modernization-plan/known-defects.md
difficulty: hard
repro: verified
----
## What landed

The implement ticket's diagnosis held, and its first phase landed close to as written. **Its prescription for the two device-side derivations did not, and that is the thing to review first** - see *Where this departs from the ticket* below.

### Phase 1 - one derivation

- `IValueManager` gained `Schema.Key FindClusteringKey(Schema.TableVar)`, implemented on `ValueManager` over `Compiler.FindClusteringKey`, as the ticket asked.
- `NativeTable.AccessPaths(IValueManager, Schema.TableVar)` is the new single derivation. It answers **the orders a table of that table variable can be read in**: the clustered tree's key first (the clustering order completed with the clustering key, or the clustering key alone where that completion is impossible), then one for each key and each declared order. `FindClusteringOrder` and `FindClusteringKey` are each asked once.
- `NativeTable.Create` builds the clustered tree on the first path and a non-clustered tree on each later path that **no tree built already can be read in** (`IsKept`, the leading-part test, which is also `IndexFor`'s lookup). That replaces both `OrderIncludesKey` and `EnsureNonClusteredIndex`'s own dedup, and it drops the duplicate tree the ticket noticed.
- `AccessPathOrder`'s completion basis moved from the clustering order to the clustering key's order; the `NOTE:` that deferred this to this ticket is deleted and the remarks now say what the basis is and why it matches `Compiler.EnsureOrderUnique`.
- `MemoryDevice.ChooseAccessPath` is a walk over `AccessPaths` and nothing else.

### Phase 2 - the named error, and the fourth derivation

- `RuntimeException.Codes.NoAccessPathForOrder = 104199` (`.cs` enum member with its doc comment, `.resx` entry): *Table "{0}" keeps no access path that can be read in {1}.* `NativeTable.IndexFor` raises it instead of indexing the list of trees with the -1 of a failed lookup.
- `LocalTable` takes its key from `AccessPaths(...)[0]` and opens through `IndexFor`; the hand-written clustered/non-clustered pair with the reversed prefix test is gone.
- **One site the ticket did not list needed the same treatment**: `TableValueScan`, both constructors (`src/engine/DAE/Runtime.Data/TableValue.cs`), which took their key from `FindClusteringOrder` - a *fifth* derivation. That worked only while the clustered tree was keyed on the clustering order verbatim; with the clustered tree now keyed on the completion, `IndexFor(FindClusteringOrder(...))` would have raised the new error for arm #5's shape. Both now take `AccessPaths(...)[0]`.

### Tests

`tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4` keeps its existing blocks unchanged (the K50 reproduction) and gains six, each with a comment saying what it is for:

| Block | What it pins |
|---|---|
| `TestClusteredKey` | arm #1 - clustering key over two columns with a second key inside it: `CheckSupported` for the inner key's order, three inserts, `TestSearchable` against `browse by`, and two `CheckCount`s |
| `TestClusteredOrderWithKeys` | arm #2 - the same fault reached through a clustered declared order spanning both columns |
| `TestClusteredOrderLedByKey` | **a regression guard, not a reproduction** - the device must offer a key's own order and not the longer clustered path that serves it |
| `TestClusteredOrderNotUnique` | arms #3 and #4 - two rows sharing the clustered order's value both insert; `CheckCount` by the table's own key for each of the three rows; `TestSearchable`; and the sequence stated outright (`312`) |
| `TestClusteredOrderWithSort` | arm #5 - `'a'` and `'A'` both insert under a clustered `order { A sort CompareText(...) }` |
| `TestOrderOnTheKey` | the declared order the clustered tree already keeps, which no longer gets a tree of its own and must still read correctly |

`coverage-manifest.json`'s `Orders` note now says what the script covers, both tickets named.

**The new script was proved to fail against the code before the fix**, by swapping the HEAD-built `Alphora.Dataphor.DAE.dll` into `artifacts/bin/DAE.Server.Tests/debug/` and running `--filter Name=Orders`: it failed with *Exceptions occurred while attempting to validate insert transition for constraint "KeyB" defined on table "General.TestClusteredKey"* caused by *Index was outside the bounds of the array*, which is arm #1 exactly. The assembly was restored afterwards and its hash checked against `artifacts/bin/DAE/debug/`. That proves the first block only - a script stops at its first failure - so the other arms were measured one at a time through the CLI instead (below).

### Documentation

- K58 in `docs/modernization-plan/known-defects.md`, citing K50 as the sibling.
- New architecture page `docs/architecture/devices/the-memory-device.md` (1,210 words), linked from `docs/architecture/devices.md` and listed in `docs/README.md`. The pointer sentence on `devices.md` had to be cut twice to fit: that page is at **1,488 of its 1,500 words** now, so the next ticket with architecture text about devices has to split it.
- **`docs/migration-notes/d4-language.md` was at exactly its 4,000-word limit, so it was cut first.** The new child `d4-language/tables-in-memory.md` took the page's two existing in-memory-device entries (one of which held a link into `docs/`, repointed for the child's depth and re-keyed in `pages.tsv`) and carries this change's entry as its third. Parent 3,550, child 962. A second entry went on `extensions-engine.md` for the `IValueManager` member, `NativeTable.AccessPaths` and `AccessPathOrder`'s new basis. Both indexes list the child; `tools/docs-migration-notes/README.md` records the cut, and its stale counts (entries, pages, `d4-language.md`'s children and size) were re-measured.
- `docs/migrating-to-4.0.md`'s sub-page list for `d4-language.md` was already missing `prepared-plans-and-the-plan-cache.md`; both it and the new child were added.
- `check_size.py`, `check_notes.py` (340 entries, 33 pages, 0 errors), `check_links.py` (4,297 links, 0 errors) and the migration-notes tool's own unit tests all pass.

## Where this departs from the ticket, and why

The ticket said to point `MemoryDevice.InternalPrepare`'s `BaseTableVarNode` arm at the **first access path** - the clustered tree's key. **That was tried and reverted**, because it makes a dormant defect in the engine's restriction planner live, and the fix for that is a change to core query planning and execution that this ticket has no business making.

Measured 2026-12-13, with that version in place, `create table U in System.Temp { A : Integer, B : Integer, key { A }, order { A, B } tags { DAE.IsClustered = "true" } }` failed with `IndexOutOfRangeException` from `ColumnConditions.get_Item` inside `RestrictNode.DetermineRestrictionAlgorithm` - while it succeeds at HEAD. The cause: that method sizes `_firstKeyNodes` by the columns of the order the **source claims** and fills it from the conditions it has, which are one per column of the **key being sought**. Those are the same list only where the claim is exactly the key. Claiming `{ A, B }` for a plain scan, and seeking by `key { A }` - which `Compiler.EnsureSearchableNode` performs directly on that scan, the key being a leading part of the claim - asks `_conditions` for a column no condition mentions. `SeekTable.InternalOpen` makes the same assumption from the other side.

So the claim stays a key order and the agreement is made from the other end:

- **`InternalPrepare` keeps `Compiler.OrderFromKey(Compiler.FindClusteringKey(...))`** (unchanged from HEAD), and `AccessPaths` guarantees a tree readable in that order. The guarantee is structural: the clustering key is one of `tableVar.Keys`, so its order is a candidate, and a candidate is either added or already served by an earlier path.
- **`InternalExecute` opens `IndexFor(node.Order)`** instead of `ClusteredIndex.Key`. The scan now gives what the plan claimed - which is arms #4 and #5 - and the two sites can no longer disagree, because the execute side reads the claim rather than re-deriving it.

That left one more trip over the same assumption, through the **ordered** scan: with the clustered path at the head of `AccessPaths`, a request for `{ B }` on `key { A }, key { B }, order { B, A } tags { DAE.IsClustered }` matched the clustered `{ B, A }` first, and the node then claimed two columns for a one-column seek. So `ChooseAccessPath` now takes **the shortest access path that can give the order asked for** rather than the first. That restores what HEAD offered for that shape, and it is defensible on its own terms: a claim should carry no more columns than it must. It keeps K50's rule that the node advertises the whole of the path it took.

Two consequences a reviewer should weigh:

1. `AccessPaths` is the orders a table **offers**, not the trees it keeps; `Create` applies the leading-part rule to decide which of them needs a tree. Conflating the two was what produced the ordered-scan trip above. Both rules are documented on `AccessPaths` and on the architecture page.
2. For a table whose clustering order is a declared order not led by the clustering key, a plain scan now reads a **non-clustered** tree, so it pays one clustered lookup per row. Recorded as a `NOTE:` at `MemoryDevice.InternalExecute` with the condition that would make it worth changing.

`debt-a-seek-needs-a-condition-per-claimed-column` is filed in `tickets/backlog/` for the planner assumption itself, with the measurement, the two sites, and the reason a D4 reproduction is not available. Nothing open touched `RestrictNode.cs` or `RestrictTables.cs` (checked by grep over every working stage).

## One more departure: a keyless table variable

`AccessPaths` as the ticket described it - `manager.OrderFromKey(manager.FindClusteringKey(tableVar))` unconditionally - **broke library registration outright**: `EnsureLibraryRegistered('TestFramework.Coverage.Base')` failed with *Unable to determine a clustering order for table variable "Object_…" because it has no non-sparse keys defined*. `SortTableBase.InternalOpen` builds the private buffer a sort materializes into with one order and **no keys at all**, and `FindClusteringKey` raises for such a table variable where `FindClusteringOrder` answers. `ClusteringKeyOrder` guards on `tableVar.Keys.Count == 0` and falls back to the clustering order, which is HEAD's basis for that shape; the remarks say why that is sound (the compiler has already made the buffer's order unique). The other shape `FindClusteringKey` refuses - keys of which none is non-sparse or tagged - was measured not to be creatable, at HEAD and after: `create table SparseOnly in System.Temp { A : Integer nil, B : Integer, key { A } tags { DAE.IsSparse = "true" }, order { B } }` is refused with the same error on both.

## Known gaps, for the reviewer

- **`IValueManager.OrderIncludesKey` now has no caller in the tree.** `NativeTable.Create` was its only one. It is a public interface member, so it was left in place rather than removed; removing it is a breaking change that would need an entry of its own.
- **`NativeTable.AccessPathOrder(IValueManager, Schema.TableVar, Schema.Order)`**, the public single-order overload, also has no in-tree caller - `AccessPaths` uses the internal overload. Kept for the same reason, with its remarks pointing at `AccessPaths` as the thing to call. A reviewer who thinks a public method nobody calls is worse than a public method removed should say so; it is 4.0-new, so no shipped extension can hold it.
- **Object identifiers.** `AccessPaths` asks `FindClusteringOrder` and `FindClusteringKey` once each, so a compile of an ordered scan now spends one or two more of the catalog's `ObjectIDGenerator` identifiers than HEAD's lazy version did (HEAD skipped `FindClusteringOrder` entirely when the first non-sparse key matched). Bounded per prepare, not per candidate, and the reason is stated at the site - but it is a real difference and nothing measures it.
- **The `ClaimAccessPath` question is moot but worth knowing about.** The reverted version numbered the claimed order from the compiling plan and attached its column sorts as dependencies, because an access path built through the value manager attaches them to nothing. The landed version does not need it - `InternalPrepare` still goes through `Compiler.OrderFromKey`, which attaches as it always did. If a later change does move the claim to the access path, that dependency attachment has to come with it.
- **Arm coverage of the new script.** Only the first block was proved against HEAD through the test harness (a script stops at its first failure). Arms #2, #3, #4 and #5 were each proved against a HEAD build through `dataphor d4 run --in-process`, as the implement ticket's own table recorded, and `TestClusteredOrderLedByKey` reproduces nothing at HEAD and is labelled as a guard in the script. A reviewer wanting arm-by-arm proof through the harness would have to run the script five times against HEAD, cutting it down each time.
- The DEBUG-only `MemoryDevice.AssertAddressableFromARow` is untouched and still guards the ordered-scan arm only.

## What was measured, and how

Through an in-process engine with no database server, over a copy of the layout's `Libraries` (`artifacts/layout/debug/bin/dataphor.exe d4 run --in-process --instance <n> --library-directory <copy> --instance-directory <temp>`), before and after, on `modernization` at `9164e64f`:

| Shape | Before | After |
|---|---|---|
| `key { A, B }` clustered + `key { B }`, one insert | *…validate insert transition for constraint "KeyB"* ← *Index was outside the bounds of the array* | inserts; `TestSearchable` by `{ B }` agrees with `browse by` |
| `key { A }, key { B }, order { A, B }` clustered, one insert | the same | inserts |
| `key { A }, order { B }` clustered, two rows sharing `B` | *Internal Index Error: "Duplicate key violation."* | both insert |
| the same table, `Count(W where A = 1 \| 2 \| 3)` | **0, 0, 0** (with `Count(W) = 3`) | 1, 1, 1; `GetRestrictionAlgorithm` still `SeekTable` |
| `key { A }, order { A sort CompareText(…) }` clustered, `'a'` then `'A'` | *The table X already has a row with A "A"* | both insert |
| `key { A }, order { A }` | worked | works |
| `key { A }, key { B }, order { B, A }` clustered | worked | works (the shape the shortest-path rule protects) |

Full-run outputs are not kept; the shapes above are the script's blocks and `dotnet test --filter Name=Orders` re-runs them.

**Filters run** (`dotnet build Dataphor.slnx` first, 0 errors):

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Sorts|Name=ScanTable|Name=Browse|Name=Tables|Name=SystemCatalog|FullyQualifiedName~MemoryDeviceConcurrencyTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=DML|Name=TableIndexer|Name=NodeOptimization|Name=SessionTables"
```

12 passed and 5 passed, 0 failed, 0 skipped. The second filter is beyond the ticket's list, added because the diff reached `TableValue.cs` and the restriction planner's claim, which neither `Orders` nor `SystemCatalog` covers.

## What review should widen to

Everything the ticket left to review, plus what the departures above touch:

- The ticket's wider ring: `TestSargabilityWithConversion`, `SessionAndProcessScopedTables`, `CreateTableFrom`, `SystemCatalogOperators`, `LibraryCoverage` and the `Debug*` scripts.
- **Restriction and order planning**, because `ChooseAccessPath`'s shortest-path rule and the claim a plain scan makes are new: the coverage scripts for restriction, order and browse, and any fixture over `GetRestrictionAlgorithm`.
- **Table values**, for the `TableValueScan` change: `SessionTables`, the catalog's virtual tables and anything that materializes a table into a variable.
- One ring is probably not enough for this diff by the project's usual measure - the change is narrow in files but sits under every read of a memory table, and `System.Temp` is where the engine materializes every intermediate result. The part commands are a defensible call here even though the diff is not build infrastructure; say so if you run them.

## The remaining arm of the same invariant

`bug-altering-a-memory-table-leaves-its-indexes-behind` is the other half: `MemoryDevice.InternalExecute`'s `AlterTableNode` arm is a `// TODO:` that returns null, so a table variable altered after its `NativeTable` was built keeps trees keyed on orders the table variable no longer has - and `AccessPaths` would now derive a different answer than the trees hold. It is filed separately and chained after this one. Nothing in this change makes it worse or better; `IndexFor`'s named error is what such a table would raise now, in place of a bounds error.
