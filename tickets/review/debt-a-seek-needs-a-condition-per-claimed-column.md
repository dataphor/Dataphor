description: When the engine looks up a single row by a table's key, it used to build the search value from the sequence the rows arrive in rather than from the key it was asked to look up, and stopped with an internal error naming nothing wherever those two differed. It now takes that one-row lookup only where the two are the same thing, and reads the matching range otherwise.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/RestrictNode.cs, src/engine/DAE/Runtime.Data/RestrictTables.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/keys.md, tools/docs-migration-notes/pages.tsv, docs/modernization-plan/known-defects.md
repro: verified
----
## What changed

Six lines of behaviour in one method, plus the remarks and records around them.

`RestrictNode.DetermineRestrictionAlgorithm` (`src/engine/DAE/Runtime.Instructions/RestrictNode.cs:761`) answers a restriction that compares every column of some key with a value by a **seek** - one lookup, at most one row - and built the seek's search value with one condition per column of the order the source *claims*, where the conditions in hand are one per column of the key being sought by. Those two are the same thing only sometimes: `Compiler.EnsureSearchableNode` guarantees that the seek order is a *leading part* of the claim and no more, and the claim is strictly longer wherever the order emitted for the source had to be completed to tell two rows apart. The loop then asked the condition list for a column no condition mentions; its indexer by column *creates* an empty entry for a column it does not hold, so indexing that entry threw and the restriction failed to **compile** with *Index was outside the bounds of the array*, naming no table, no column and no statement.

The seek is now taken only where `seekOrder.Equals(SourceNode.Order)` - `Schema.Order.Equals` being "same count and equivalent", which is "the source claims the seek order and nothing more". Where it is not, the node asks whether the conditions can drive a `ScanTable` (`DetermineIsScanable`, then `DetermineScanConditions`) and uses one if they can; where they cannot, the algorithm stays the `FilterTable` it was initialized to. The `_firstKeyNodes` loop is unchanged and now sits inside the seek branch. Nothing else moved: `Order` is still the source's claim, and the ordered read `EnsureSearchableNode` inserted stays in `Nodes[0]` whichever branch is taken.

Four documentation changes travel with it, three of them corrections to remarks that stated the old consequence (`MemoryDevice.InternalPrepare`, `MemoryDevice.ChooseAccessPath`, `NativeTable.AddAccessPath`, and the comment above `TestClusteredOrderLedByKey` in `Orders.d4`): what each is really saying - the shortest access path is still the right path, because the claim decides whether the engine can seek - is kept, and only the consequence changes, from an internal error to a scan. `docs/architecture/devices/the-memory-device.md` was read and needs nothing: it says the claim should not carry columns "which a consumer may have no condition for" and claims no error.

## Measured, before and after

Both at `083a84d2` with the engine the layout was built from, through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copied `Libraries` folder with no database server, on `create table PR in System.Temp { A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = "false" } }` holding `(1,10), (2,20), (3,30)`. The `count=` figures come out of `Execute('raise Error(''count='' + Count(<expr>).ToString());')` inside a `try ... except`, because the failure is a *compile* failure and a plain `try` around the statement does not catch one - only the dynamic `Execute`, which compiles at run time, turns it into something catchable. That is also why `CheckCount` in the coverage script reproduces it: `CheckCount` is built on `Execute`.

| statement | before | after |
|---|---|---|
| `Count(PR where U = 10)` | *Index was outside the bounds of the array* | 1 |
| `Count(PR where U > 15)` | 2 | 2 |
| `Count(PR where U >= 10 and U <= 10)` | 1 | 1 |
| `Count(PR where U >= 20 and U <= 20)` | 1 | 1 |
| `Count(PR where U >= 15 and U <= 15)` | 0 | 0 |
| `Count(PR where A = 1)` | 1 | 1 |
| `Count(TableVars where Name = 'System.TableVars')` | 1 | 1 |
| `GetRestrictionAlgorithm('PR where U = 10')` | `SeekTable` | `ScanTable` |
| `GetRestrictionAlgorithm('PR where A = 1')` | `SeekTable` | `SeekTable` |
| `GetRestrictionAlgorithm('PR where U >= 10 and U <= 10')` | `ScanTable` | `ScanTable` |

On a table whose promise is broken - `(1,10), (2,20), (3,20), (4,30)` - `Count(PD where U = 20)` answers **2** after the change, beside `Count(PD where U >= 20 and U <= 20)` 2 and `Count(PD where U > 15)` 3, which were 2 and 3 before as well. That is what a restriction by any column that is not a key already answered, and it is why the coverage block pins the count and not the algorithm name - see *Where a reviewer should push* below.

One thing the plan ticket expected that turned out to be wrong, and which matters for the blast radius. It said nothing in `libraries/`, `samples/` or `tests/` declares an unenforced key on a memory table. The `Frontend` and `Security` libraries declare plenty: `Storage.Enforced = "true"` is the deprecated spelling that `Compiler.GetEnforced` rewrites to `DAE.Enforced = "false"` (note the inversion), and their tables live in a `SimpleDevice`, which is a subclass of `MemoryDevice`. What saves them is narrower and had to be measured: **every one of those tables has exactly one key**, so that key is the clustering key, the claim is the seek order, and the seek was always correct there. Verified both by a scan of every `create table` block under `libraries/`, `samples/` and `tests/` (six tables anywhere in the tree have more than one key with an unenforced one, and all six are test fixtures) and live - `Frontend.DocumentTypes where ID = 'd4'` answers 1 by a `SeekTable`, and the two-column key of `Frontend.DocumentTypeDesigners` is a `SeekTable` too, after `RegisterLibrary('Frontend', true)`.

## Tests

One block in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, in the existing `TestUnenforcedKey` block at line 107 - the one whose promise is kept, which is already exactly the declaration this needs:

| test | what it verifies |
|---|---|
| `CheckCount('TestUnenforcedKey where U = 20', 1)`, `= 25` → 1, `= 15` → 0 | the reproduction: a restriction by the columns of an unenforced key on a memory table compiles and answers, at a value present, a second value present, and one absent |
| `CheckRestrictionCount('TestUnenforcedKey where A = 2', 1, 'SeekTable')` | the control: `{ A }` is the clustering key, so nothing is re-ordered, the claim is the seek order, and this restriction is still one lookup - the half of the plan choice that must not move |

**The reproduction was proved, not assumed.** `src/engine/DAE/DAE.csproj` was built in a detached worktree at `HEAD` (`9ada61ea`) and that one `Alphora.Dataphor.DAE.dll` copied over `artifacts/bin/DAE.Server.Tests/debug/`, so the new script ran against the old engine: `Orders` failed, with *Runtime error: Index was outside the bounds of the array ... (operator:TestFramework.Coverage.Base.CheckCount(System.String, System.Integer)@3:1) <= IndexOutOfRangeException*. The fixed assembly was then restored and its MD5 checked against `artifacts/bin/DAE/debug/`, and `Orders` re-run green; the worktree is removed and pruned.

No C# test. The source ticket expected one over `RestrictNode` because it believed no D4 reached the shape; a D4 reproduction exists, so it belongs in the coverage script at the lowest layer that shows the defect. A sentence naming this ticket was added to the `Orders` note in `tests/DAE.Server.Tests/coverage-manifest.json`, beside the five defects already named there.

## What was run

Build: `dotnet build Dataphor.slnx` - 0 errors, 203 warnings (all pre-existing `WFDEV`/`CS0618` in the Windows projects). Run again after editing `Orders.d4`, because a coverage script runs from `artifacts/layout/`, not from `tests/libraries/`, so `--no-build` against an unrebuilt layout runs the previous copy.

Targeted tests, once:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=NodeOptimization|Name=ScanTable|Name=TestSargabilityWithConversion"
```

6 of 6 passed (the filter matches each coverage case plus `StatementChangeCheck`'s pass over them). `NodeOptimization` is the one that asserts `SeekTable` for a full-key equality; `ScanTable` is the 520-subtree script for the algorithm this change now reaches more often; `TestSargabilityWithConversion` is the one other fixture in the tree whose table carries an unenforced key beside another key (`RV`, `key { ID }` and `key { OrderNo } tags { DAE.Enforced = "false" }`, with a transition constraint that restricts by `OrderNo`). Regression testing is review's.

Documentation gates: `python tools/docs-migration-notes/check_notes.py` (360 entries on 35 pages, 0 errors), `python tools/docs-size-check/check_size.py` (65 files, 0 over the limit; `keys.md` measured 1,707 of its 4,000 words afterwards), `python tools/docs-link-check/check_links.py` (4,312 links, 0 errors).

## Where a reviewer should push

- **The claim that every seek which works today still works.** The argument is that after `EnsureSearchableNode` the claim is always the seek order or an extension of it, so `Equals` is false only in the shape that used to throw. That is inspection of two branches of `EnsureSearchableNode` plus `MemoryDevice.ChooseAccessPath`, backed by `NodeOptimization` and the `A = 2` control above - not by an exhaustive enumeration of what every device can claim. A reviewer who can think of a device or a plan shape where the claim is an extension of the seek order *and the seek was nonetheless right* should say so; the cost there is a lost optimization, not a wrong answer.
- **`ScanTable` over a claim longer than its conditions.** `ResolveKeys` loops over `Node.Order.Columns.Count` but reads `ClosedConditions`/`OpenConditions` only below `ClosedConditions.Count + OpenConditions.Count`, and `CreateKeys` builds a search row only that wide, so the extra columns are left alone. The leading columns resolving at all depends on `Order.Columns[index].Column` being the same object the conditions are keyed on, which holds because `CopyOrder` maps each column through `TableVar.Columns[...]` and `Conditions.IndexOf` compares by reference. Worth a second reading - it is the one place where the fix leans on object identity rather than on a test.
- **Cursor capabilities.** `ScanTable.InternalFirst` uses `Prior()` and `GetKey()` on the source, and `DetermineAccessPath` now adds `BackwardsNavigable | Searchable` where it used to add `BackwardsNavigable` alone for this shape. The argument that this is safe is that the pre-existing `else if (_isScanable)` branch asks exactly the same of a source made searchable the same way, and that `ScanTable.Direction` is never assigned anywhere, so both paths always run forwards. If that reasoning is wrong it is wrong for the existing scan path too.
- **The comment-to-code ratio** in the seek branch is roughly 20 lines of remark to 15 of code. It matches the house style of the surrounding files (`SortTableBase.InternalOpen`, `MemoryDevice.ChooseAccessPath`, `NativeTable.AddAccessPath` all carry remarks of that weight) and every paragraph of it states something the code cannot - but a reviewer who thinks it says too much should cut rather than leave it.
- **The pinned count rather than the algorithm.** `CheckRestrictionCount` was available and tempting for the `U = 20` arm, but which algorithm this shape gets is exactly what `decide-what-an-unchecked-uniqueness-rule-promises` (in `tickets/blocked/`) may change: under that ticket's proposed answer the claim becomes the seek order again and the seek comes back, and a test that has to be rewritten when a decision lands is worth less than the contract it pins. A reviewer who disagrees should say which contract the algorithm name would be pinning.

## Known gaps

- **`Diagnostics.GetRestrictionAlgorithm` fails on a device-supported restriction, and this ticket did not fix it.** Met while measuring: `GetRestrictionAlgorithm('TableVars where Name = ''System.TableVars''')` answers *Object reference not set to an instance of an object*, because the catalog device answers that restriction itself, `RestrictionAlgorithm` is therefore null, and `SystemGetRestrictionAlgorithmNode.InternalExecute` reads `.Name` off it (`src/engine/DAE/Runtime.Instructions/SystemNodes.cs:1170`). `SystemGetJoinAlgorithmNode` has the same shape three lines below. It is pre-existing, outside this ticket's one site, and what it *should* answer for a restriction nobody planned an algorithm for is a design call rather than an obvious local fix - so it was left alone deliberately rather than overlooked. Review's to file or to decline; the operator is a test diagnostic and no shipped coverage script calls it on a device-supported restriction.
- **No measurement of what the scan fallback costs.** The ticket says "one pass over the matching range instead of one lookup" and that is what the algorithms do, but nothing here times it. No claim of a factor or a complexity class is made anywhere in the change or the records.
- **The `FilterTable` arm is unreached by any test.** It is taken where `DetermineIsScanable` refuses - an argument that is not functional, deterministic or repeatable - and no fixture constructs a seekable restriction with a longer claim *and* such an argument. It is the branch the method was initialized to and is the always-correct general algorithm, so the risk is a missed optimization rather than a wrong answer; worth knowing that it rests on reading rather than on a run.
- **The "every shipped table has one key" check is a text scan plus two live probes**, not a catalog query. The scan parses `create table` blocks with a brace matcher over `.d4` files under `libraries/`, `samples/` and `tests/`; a table declared by a C# extension, or one whose keys arrive by `alter table` in an upgrade script, would not appear in it. The two live probes (`Frontend.DocumentTypes`, `Frontend.DocumentTypeDesigners`) confirm the two shapes the scan found in `Frontend`.
