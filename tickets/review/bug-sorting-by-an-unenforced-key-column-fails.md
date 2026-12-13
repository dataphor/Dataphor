description: A table may declare a uniqueness rule and tell Dataphor not to check it. If the data then breaks that rule, sorting the table by those columns used to stop with an internal error that named nothing; it now sorts, in a stated sequence. Review the fix.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language.md, docs/migration-notes/extensions-engine.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: medium
----
## What changed

One condition, two remark blocks, one coverage block and two migration-notes entries. The build is green and the targeted tests pass; the measurements below were all made on this machine on 2026-12-13, against `de953a12` as the before.

### The condition

`Compiler.IsOrderUnique` (`src/engine/DAE/Compiling/Compiler.cs:3610`) now requires a key to be *policed* as well as non-sparse before it will say an order over that key's columns tells any two rows apart:

```csharp
if (!key.IsSparse && Convert.ToBoolean(MetaData.GetTag(key.MetaData, "DAE.Enforced", "true")) && OrderIncludesKey(plan, order, key))
```

It reads the `DAE.Enforced` **tag**, not `Schema.Key.Enforced`, and it reads it without mutating anything. Both of those are deliberate and both carry a remark at the site:

- Key inference carries a key's `IsSparse` and its metadata onto an inherited key and does **not** carry `Enforced` (`TableNode.CopyKey`, `Schema.TableVar.CopyTableVar`), so the flag reads `true` on every key of a restrict, a project or a join over an unenforced one. Reading the flag fixes only the base-table arm; reading the tag fixes all of them. `debt-key-inference-drops-whether-a-key-is-policed` (in `tickets/backlog/`) owns that gap, and the remark says to come back to `key.Enforced` when it lands.
- `Compiler.GetEnforced` is not called, because it rewrites the metadata it is handed and warns once per compile - it carries its own accepted-tradeoff `NOTE:` saying so at `Compiler.cs:3170`. The deprecated `Storage.Enforced` spelling is already translated by `CompileKeyDefinition` before any key exists, and that was measured rather than assumed (below).
- `!key.IsSparse` still reads the flag, because inference does carry `IsSparse`. The asymmetry is the thing a later reader is most likely to "tidy", so the remark names it.

`Compiler.FindClusteringOrder` and `Compiler.FindClusteringKey` already read `DAE.IsClustered` with exactly this non-mutating `MetaData.GetTag(key.MetaData, …, "false")` shape in the same loop, so the condition does read naturally as something `FindClusteringKey` could share later. **That is what `bug-a-clustering-key-may-be-one-two-rows-can-share` (`tickets/backlog/`) is about, and it was not touched.** Its site is `Compiler.cs:3494`, the `!key.IsSparse` in `FindClusteringKey`.

### The remarks at the sort buffer

No run-time guard was added to `SortTableBase.InternalOpen` (`src/engine/DAE/Runtime.Data/OrderTables.cs:162`). The remarks there now state the invariant the buffer depends on - the node's order is a total order over the node's table variable - where it is established (`Compiler.EnsureOrderUnique`, with `Compiler.IsOrderUnique` deciding whether completing is needed), why the buffer's clustered tree is keyed on that order alone (it carries no keys, so `Compiler.FindClusteringOrder` falls back to the first order), and that a partial order therefore surfaces as the tree's own `Duplicate key violation` naming nothing. The existing `// TODO: Rewrite this...` was left where it is.

## How to check it

### The behaviour, measured

Through `dataphor d4 run --in-process` over a copied `Libraries` folder, over

```
create table T in System.Temp { A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = "false" } };
```

holding `(1, 10), (2, 20), (3, 20), (4, 30)` - two rows sharing `U` - opening each cursor and stepping it three times. The before column is a worktree at `de953a12` with only `src/engine/DAE/DAE.csproj` built and that one assembly copied over a copy of the layout's `bin`.

| What was run | Before | After |
|---|---|---|
| `cursor((T where A > 0) order by { U })` | `Internal Index Error: "Duplicate key violation."` | ok |
| `cursor(T browse by { U })` | same error | ok |
| `cursor(T order by { U })` | ok | ok |
| the same with `tags { Storage.Enforced = "true" }` instead, restrict-order arm | same error | ok |
| the same with `Storage.Enforced`, browse arm | same error | ok |
| the sequence of `(T where A > 0) order by { U }`, by `A` | n/a (it failed) | `1234` |

The fourth and fifth rows are the probe the ticket asked for: the deprecated spelling (where `"true"` means *not* enforced) reaches the new condition, which confirms `CompileKeyDefinition` has already rewritten it to `DAE.Enforced = "false"` by the time a key exists. Had it not, the tag read would have defaulted to `"true"` and those two rows would still fail.

### What an application can notice, measured

- **The advertised order.** `Diagnostics.ShowPlan` over `select (T where A > 0) order by { U }`: the `OrderNode`'s order was `order { U asc }` before and is `order { U asc, A asc }` after. For `select T order by { U }` it was `order { U asc, A asc }` both before and after - the in-memory device already reports the completed order as the access path it serves (that is `bug-a-memory-table-order-index-uses-a-random-key`'s fix), which is also why that arm never failed.
- **The order-dependent aggregate warning fires where it did not.** `Concat(N from W order by { U })` over the same shape now draws *Order specified for order-dependent aggregate operator invocation "System.Concat" must include some key of the source expression* and did not before. It is a warning: the statement still compiles and runs. `order by { A }`, over the enforced key, draws nothing either way. The site is `AggregateNodes.cs:72`, and it reads `orderNode.RequestedOrder`, which `BaseOrderNode.DetermineDataType` copies rather than completes - that is why the change is visible there.
- **`explode` does not change.** `Count(E explode by Parent = parent Node where IsNil(Parent) order by { U } include level LLevel)` draws no warning before or after. The site (`Compiler.cs:14985`) reads `rootNode.Order`, which *is* the completed order, so the change is invisible to it. The source ticket predicted a warning here; it does not happen, and the migration note says so rather than repeating the prediction.
- **A SQL device's emitted `order by` does not change.** Measured through `TestFramework.SQLRecorder` with `D4ToSQL` against the SQL Server device, no database server: six expressions (`order by { U }`, `browse by { U }` and `(… where A > 0) order by { U }` over an unenforced-key table, the first two over an *enforced*-key table, and an `order by` over a declared order) all emit `order by "A" asc`, byte for byte identical before and after. The reason is not subtle once seen: the device never serves an order over a non-clustering column at all - the golden `tests/goldens/devices/MSSQL/Query.Order.sql` shows `Employee order by { Name }` emitting `order by "ID" asc` - so the engine sorts above the device either way. The source ticket's claim that the emitted `order by` gains columns is **false** and was dropped from the migration note.

### The reproduction

A block in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4`, immediately after `TestUnenforcedKey`, which is left exactly as it was - the pair is what shows the promise kept beside the promise broken. The new block covers all three arms of the table above and asserts the sequence of two of them outright.

**This is the one test this ticket adds.** It verifies: that a sort by an unenforced key's columns over data that breaks the promise completes at all; that the engine's own sort and the browse agree; that the device-served `order by { U }` still works; and that each sorted arm gives four rows in the sequence `1234`, which is what rules out a sort that agreed with the browse by dropping the duplicate row from both.

Proved to fail before the change: the block's first `TestSearchable` raises `Internal Index Error: "Duplicate key violation."` on the worktree build. A coverage script stops at its first failing block, so only that one arm is proved by running the script; the other two are proved individually by the table above.

No `CheckCount`, although the ticket asked for one: `CheckCount` wraps its argument in `Count(<expr>)`, and `Count`'s argument grammar does not accept an `order by` or `browse by` clause (*Syntax error near "by"*, with and without surrounding parentheses). The two written-out sequence walks pin the count and the sequence together, which is what the `CheckCount` was for; the script says so at the site.

### Docs

- `docs/migration-notes/d4-language.md`: one entry, `Look for` = `DAE.Enforced`, `Storage.Enforced`. It carries only what was measured above, including the two things measured *not* to change.
- `docs/migration-notes/extensions-engine.md`: one entry, because `Compiler.IsOrderUnique` is a public static member whose answer changed and `Compiler.EnsureOrderUnique` completes more orders through it. The precedent is the entry beside it about `IValueManager.FindClusteringKey` and `NativeTable.AccessPaths`, which is the sibling change.
- `tools/docs-migration-notes/pages.tsv`: one line each. `python tools/docs-migration-notes/check_notes.py` reports 343 entries on 33 pages, 0 errors; `python tools/docs-size-check/check_size.py` reports 62 files checked, 0 over the limit.
- `tests/DAE.Server.Tests/coverage-manifest.json`: the `Orders` note gains a sentence for the new reproduction, and loses the phrase "the two defects" - the script has reproduced four for some time and the count was already stale.

## Tests run

Build: `dotnet build Dataphor.slnx` - 0 errors.

One targeted run, 31 tests, all passing:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Cursors|Name=AggregateOperators|Name=JoinKeyInference|Name=DeferredConstraintsWithKeys|Name=KeyAffectingUpdate|Name=References|Name=TestSargabilityWithConversion|FullyQualifiedName~CopiedKeyEnforcementTest|FullyQualifiedName~DeviceTranslationGoldenTests|FullyQualifiedName~CursorTest"
```

Why those: `Orders` is the script this ticket changes; `AggregateOperators` because the order-dependent aggregate warning path changed and that script is the only one exercising `Concat` over an ordering; `Cursors`, `JoinKeyInference`, `DeferredConstraintsWithKeys`, `KeyAffectingUpdate` and `References` cover key inference and ordered cursors, which is what `IsOrderUnique` feeds; `CopiedKeyEnforcementTest` because it is about enforcement of a copied key; the two `DeviceTranslationGoldenTests` fixtures because the SQL emission claim had to be checked against the goldens as well as by hand. No pre-existing failures surfaced, so nothing was written to `tickets/.pre-existing-error.md`.

## For the reviewer

Worth a second pair of eyes, in rough order of how much judgement went into it:

- **The tag-not-flag read.** It is a deliberate workaround for a defect filed separately, and the remark is long because of it. Judge whether the remark earns its length and whether the pointer to `debt-key-inference-drops-whether-a-key-is-policed` is enough to make sure the workaround is actually undone when that lands.
- **No guard at the sort buffer.** The argument for remarks instead of a check is that re-deriving the answer costs a possible compile per cursor open, for a condition with no known way to arise. If you disagree, the cheap middle ground is an assertion rather than a full re-derivation - but note that the condition the buffer could cheaply check is not "is the order unique" but "does the tree have keys", which is always false here.
- **The second migration-notes entry.** `extensions-engine.md` grew by one entry for a behaviour change with no signature change. If the project's reading is that only signature changes earn an extensions entry, this one should go.
- **`d4-language.md` has little room left.** It measured 3,944 words of its 4,000 after this entry (`python tools/docs-size-check/check_size.py`; re-measure rather than quoting that). The next ticket owing it an entry will have to split the page, by the method `tools/docs-migration-notes/README.md` records. No action here - the page is under the cap - but it is the kind of thing that surprises the next agent.

## Review findings

- The sole-non-sparse-key-is-unenforced shape cannot even be populated: `create table R in System.Temp { A : Byte, U : Byte, key { U } tags { DAE.Enforced = "false" } }` followed by two rows sharing `U` fails at the *insert*, identically before and after this change, because `FindClusteringKey` names that key and the table's own clustered tree refuses the second row. That is `bug-a-clustering-key-may-be-one-two-rows-can-share`, which already carries a `NOTE:` at its site (`NativeTable.ClusteringKeyOrder`); not re-filed, and nothing here makes it better or worse. Measured both ways.
- Parked as a code remark rather than a ticket: that this condition should go back to `Schema.Key.Enforced` once key inference carries the flag. The remark is at `Compiler.IsOrderUnique` and names the ticket that owns the flag.
- Parked as a code remark rather than a ticket: what the sort buffer in `SortTableBase.InternalOpen` depends on, and why no guard was added. At the site.
- Measured and dropped rather than written down as fact: the source ticket's claim that a SQL device's emitted `order by` gains columns, and its claim that `explode` draws a new warning. Neither happens; both are stated as measured non-changes in the migration note so the next reader does not re-derive them.
