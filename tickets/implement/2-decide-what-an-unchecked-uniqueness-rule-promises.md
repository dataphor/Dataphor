description: A table can tell the server not to check one of its uniqueness rules, promising that the application keeps the values unique itself. The server has been deciding for itself that such a promise means nothing, and re-sorting every query over those columns to compensate. It is now settled that the promise can be relied on, so that compensation comes out.
prereq: name-the-key-a-duplicate-row-breaks
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, docs/migration-notes/d4-language/keys.md, docs/migration-notes/extensions-engine.md, docs/modernization-plan/known-defects.md, tickets/backlog/debt-key-inference-drops-whether-a-key-is-policed.md
difficulty: hard
----
Decided by the repository owner, 2026-12-18: "Let's assume that the underlying uniqueness will be enforced, otherwise there is no point for the declaration. Align around that." A key tagged `DAE.Enforced = "false"` is therefore a promise the server **may rely on** when it plans and orders a table. `docs/reference/tags.md` now says so, in the `Enforced` section - that edit has landed and is the specification this ticket implements against.

## The one condition that changes

`Compiler.IsOrderUnique` (`src/engine/DAE/Compiling/Compiler.cs:3668`) decides whether an order over a table's columns already tells any two rows apart. Since `bug-sorting-by-an-unenforced-key-column-fails` it has answered "no" for an order over an unenforced key's columns:

```
if (!key.IsSparse && GetBooleanTag(key.MetaData, "DAE.Enforced", true) && OrderIncludesKey(plan, order, key))
```

The tag read comes out, leaving the condition the engine had before 4.0:

```
if (!key.IsSparse && OrderIncludesKey(plan, order, key))
```

Everything else follows from that one line. `Compiler.EnsureOrderUnique` stops appending the clustering key to such an order, so a plan node over those columns carries the order the statement asked for and nothing more.

## What does *not* change, and why - read this before touching NativeTable

The blocked ticket proposed that the server also "physically stores the table as though" an unenforced key identifies a row, which would mean changing `NativeTable.AccessPaths` (`src/engine/DAE/Runtime.Data/NativeTable.cs:180`) to key a tree on such a key directly instead of on the key's order completed with the clustering key. **Do not make that change.** It was measured, and the original product forbids it.

The header of `tests/libraries/TestFramework.Coverage.Scripts/Documents/TestSargabilityWithConversion.d4` - an Alphora coverage script from 2009, which the port inherited unaltered - states as one of the things that script verifies:

> In addition, the test verifies that the internal index created to support an unenforced key is created non-unique, and that deferred transition constraints can be used to enforce an alternate key at transaction boundaries.

Its body is the use case the declaration exists for: a table with `key { OrderNo } tags { DAE.Enforced = "false" }` and a transition constraint that polices the same columns, and then two updates inside one transaction that swap two rows' `OrderNo` values. The intermediate state holds a duplicate; the transition constraint is checked at the transaction boundary and passes. That only works if the device's index for the unenforced key tolerates the transient duplicate. Before 4.0 the device got that tolerance by appending a randomly generated value to the index's key; `bug-a-memory-table-order-index-uses-a-random-key` replaced the random value with the clustering key, which keeps the tolerance and makes the sequence deterministic. The `key.Enforced` read at `AccessPaths` is that repair, not a reading of the tag's meaning.

Measured 2026-12-18 at `6b1c32d7`: with **both** predicates changed, three coverage scripts fail - `Orders`, `Tables` and `TestSargabilityWithConversion` - and the broken-promise table in `Orders` can no longer be loaded at all. With **only** `IsOrderUnique` changed, the whole coverage-script suite passes but for one block of `Orders` - both parts run (`[A-Ra-r]` and its complement): 75 passed, 1 failed, 11 skipped, then 52 passed, 0 failed, 9 skipped, the skips being the cases that need a database server. The one failure is the block this ticket rewrites. So the narrow change is the one that applies the decision without contradicting the product's own specification: the compiler relies on the promise, and the storage goes on not relying on it, which costs the compiler nothing - storage that stores *more* than it must can never make a reliance wrong.

The decision is about reliance, and reliance is what `IsOrderUnique` is. Record the declined half as an accepted tradeoff at the `AccessPaths` site, so the next reviewer does not "align" it: say that the index for an unenforced key that is not the clustering key is deliberately non-unique, name the 2009 script and the deferred-enforcement pattern as the reason, and give the revisit condition - a decision that withdraws the deferred-enforcement pattern.

**This is the one thing a reviewer should push on**, and it is named here so they can: the owner's sentence could also be read as "make the storage unique too", and the argument for not doing that rests on the 2009 header above plus the project rule that an existing D4 test script's expectations are the record of correct behaviour and are never edited to make a change pass.

## What an application sees, measured

All measured 2026-12-18 at `6b1c32d7` through `dataphor d4 run --in-process` over a copied library folder, with the narrow change built into `src/engine/DAE/DAE.csproj` in a throwaway worktree and that one assembly swapped into a copy of the runtime layout. The table is `create table T in System.Temp { A : Byte, U : Byte, key { A }, key { U } tags { DAE.Enforced = "false" } }`.

**Where the promise holds** - rows `(1,10), (2,20), (3,30)`:

| Expression | Before | After |
|---|---|---|
| `T order by { U }`, `T browse by { U }` | succeed, sequence by `{ U, A }` | succeed, same sequence (the device's tree is unchanged) |
| the order such an expression advertises | `order { U asc, A asc }` | `order { U asc }` |
| `Count(T where U = 10)` | 1, by a `ScanTable` | 1, still by a `ScanTable` |

The restriction algorithm does **not** go back to a seek, and `Count` does not change. K61 in `docs/modernization-plan/known-defects.md` predicts that it would - "whose proposed answer would make the claim the seek order again and bring the seek back" - and that prediction is wrong for this application: the in-memory device advertises the *completed* order as its access path, so the source still claims one column more than the restriction holds a condition for, and `RestrictNode` still answers with a scan. So `debt-a-seek-needs-a-condition-per-claimed-column` stays in force and its migration note stays accurate. Correct that sentence of K61.

**Where the promise is broken** - rows `(1,10), (2,20), (3,20), (4,30)`:

| Expression | Before | After |
|---|---|---|
| loading those four rows | accepted | accepted (the device's index is non-unique by design) |
| `Count(T where U = 20)` | 2 | 2 |
| `T order by { U }` | succeeds, `1234` | succeeds, `1234` (served from the device's own tree, which is keyed `{ U, A }`) |
| `T browse by { U }` | succeeds, `1234` | **refused** |
| `(T where A > 0) order by { U }` | succeeds, `1234` | **refused** |

Both refusals are today *Internal Index Error: "Duplicate key violation."* out of the buffer that a browse and a sort materialize into - the buffer carries the node's one order and no keys, so its clustered tree is keyed on that order alone and the second of two tied rows has nowhere to go. That refusal is what the decision asks for ("the server reports ... the order it cannot complete"), but it has to say so: `name-the-key-a-duplicate-row-breaks`, this ticket's prereq, puts the report in `NativeTable` and gives the unnamed-buffer branch a message naming the order. **That branch has no reproduction until this ticket lands**, so pinning it is this ticket's job.

The asymmetry in the last three rows is real and is the pre-4.0 behaviour: a read the device can serve from its own non-unique tree succeeds, and a read the engine has to buffer refuses. It is not a new defect and should not be filed as one.

## Edge cases & interactions

- **The system catalog.** Every key of every catalog table in `src/engine/DAE/Schema/SystemCatalog.d4` carries `DAE.Enforced = "False"` - about a hundred keys - and the catalog's own store guarantees uniqueness. This change makes the engine rely on them, which is what they were always written for. The visible effect is that a partial order over a catalog table's key loses the tie-break column that was appended to it since `bug-sorting-by-an-unenforced-key-column-fails`. *Verified by: the whole coverage suite, every case of which builds a catalog; measured as 148 of 148 scripts passing bar the one block below.*
- **`Compiler.AggregateNodes` and the order-by warning.** `AggregateNodes.cs:72` and `Compiler.cs:15145` ask `IsOrderUnique` and warn when it says no. The warning that `bug-sorting-by-an-unenforced-key-column-fails` introduced for an order-dependent aggregate over an unenforced key's columns goes away again. *Verified by: the `AggregateOperators` and `Aggregates` coverage scripts compile through those paths; a warning is not a result, so neither pins it.*
- **The two records of whether a key is policed.** The condition currently reads the `DAE.Enforced` **tag** rather than `Schema.Key.Enforced`, because key inference carries metadata to an inherited key and drops the flag. Removing the read removes the workaround, and with it the long remark that explains it. `tickets/backlog/debt-key-inference-drops-whether-a-key-is-policed` names `Compiler.IsOrderUnique` as the first reader that needed the question answered and says "when this lands, `Compiler.IsOrderUnique` goes back to reading `Schema.Key.Enforced`". That is no longer true - it reads neither. Edit that ticket in this commit: `NativeTable.AccessPaths` and the `Keys` catalog operator are the readers that remain, which weakens the case for the work without removing it. *Verified by inspection.*
- **`alter table ... alter key ... alter tags`.** `bug-altering-whether-a-key-is-checked-is-not-acted-on` landed the behaviour that switching a check off lets a duplicate in, and `Tables.d4:154` pins it. Measured with the narrow change: that block still passes, because the key being switched is not the clustering key and the device's index for it is still non-unique. *Verified by: `Name=Tables`, measured passing.*
- **`DDLNodes.AlterKeys`.** The remark at `src/engine/DAE/Runtime.Instructions/DDLNodes.cs:1403` explains the order of the rows-check and the flag move by saying "a key the engine has been told to police is one the compiler may read the table in on its own (`Compiler.IsOrderUnique`)". After this change the compiler may read the table in *any* non-sparse key, policed or not, so that clause no longer distinguishes anything. The ordering itself is still right - the check reads the table before the key gains its constraint. Reword the clause; do not change the order of the statements. *Verified by inspection and by `Name=Tables`.*
- **A SQL device.** A SQL device keeps no unique index for an unpoliced key, so a SQL-device table really can hold rows that break the promise, and a sort or browse by those columns will now refuse them. There is no database server in this environment, so this is reasoned rather than measured; say so in the handoff and do not claim a measurement. The `DeviceTranslationGoldenTests` fixture shows what SQL a device *emits*, which this change does not touch.
- **`SortTableBase`'s remark about reachability.** `src/engine/DAE/Runtime.Data/OrderTables.cs:163` says no guard is added there because the partial-order condition "now has no known way to arise". After this change it arises exactly where the promise is broken. Rewrite that paragraph to say so, and to point at the report the prereq added rather than at the absent guard. *Verified by: the coverage block below, which reaches it.*
- **`Schema.Order.Equals` and the plan cache.** A plan compiled before this change and cached carries the completed order. Nothing persists a compiled plan across a build, so this matters only within one server's lifetime and cannot be reached by an upgrade. *Verified by inspection.*

## Tests

**Rewrite** the `TestUnenforcedKeyDuplicates` block in `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4` (it starts at line 135 with the comment, and the table is created at line 141). This is the one place in the project where an existing D4 test's expectations are deliberately changed, and the project's rule is normally never to touch one - so say it out loud in the handoff. The authorisation is this ticket: those expectations were written by `bug-sorting-by-an-unenforced-key-column-fails` as the port's own reading of a question that is now settled the other way.

What the rewritten block asserts, which is what was measured above:

- the four rows, two of them sharing a `U` value, are still **accepted** into the table - the device's index for a non-clustering unenforced key is non-unique by design;
- `select TestUnenforcedKeyDuplicates order by { U }` is still supported by the device and still gives `1234`, read from the device's own tree;
- `TestUnenforcedKeyDuplicates browse by { U }` is **refused**, with the new error code the prereq added for an order a buffer cannot be kept in - use `CheckErrorCode`, not a message match;
- `(TestUnenforcedKeyDuplicates where A > 0) order by { U }` is refused the same way.

Rewrite the comment above the block with it: the old one narrates the mechanism of a defect that is now the specified behaviour. The new one should say what the block pins - that a read the device can serve succeeds and a read the engine must buffer is refused, and why - and cite `docs/reference/tags.md` rather than a ticket slug.

The `TestUnenforcedKey` block above it (the promise-keeping table, line 107 onwards) **passes unchanged** and keeps its assertions. Its comment names `Compiler.IsOrderUnique` and the completion as the composition of `debt-a-seek-needs-a-condition-per-claimed-column`; that composition no longer holds for the reason stated - the completion now comes from the *device's* access path rather than from the compiler - so correct that sentence without touching an assertion.

Add nothing else. In particular no test for the catalog's keys, for the vanished aggregate warning, or for the order a cursor descriptor advertises: the first is exercised by every case in the suite, the second is a warning rather than a result, and the third was pinned by nothing before.

## Documentation

- `docs/migration-notes/d4-language/keys.md` - the first entry on that page is `bug-sorting-by-an-unenforced-key-column-fails`'s, and this change reverses it. Supersede it: an entry saying that a sort or a browse by an unenforced key's columns relies on the promise again, that where the promise holds nothing changes except that such an expression advertises the order the statement asked for rather than that order plus the clustering key, that where the promise is broken a read the engine has to buffer is now refused by name rather than succeeding, and that the order-dependent-aggregate warning that entry announced no longer fires. Follow the page's own convention for superseding rather than editing the old entry in place - read how the page has handled this before and match it. The `Look for` cell is `DAE.Enforced`, `Storage.Enforced`, `order by` and `browse by`.
- `docs/migration-notes/extensions-engine.md` - the entry at line 25 is about `Compiler.IsOrderUnique`'s changed answer and is now wrong in both directions. Supersede it the same way: the method answers true again for an order over a non-sparse key whatever its enforcement, `Compiler.EnsureOrderUnique` stops completing such an order, and an extension that reads `Schema.Key.Enforced` to decide whether an order is total should call `IsOrderUnique` instead.
- `docs/modernization-plan/known-defects.md` - K60's closing sentence says what the tag promises "is a decision for a human, filed as `decide-what-an-unchecked-uniqueness-rule-promises`", and K61's says the decision "would make the claim the seek order again and bring the seek back". Both are now answered, and the second is answered *differently from how it predicted*. Correct both, citing `docs/reference/tags.md`. Do not add a new K-row: this is a decision applied, not a defect found.
- Run `python tools/docs-migration-notes/check_notes.py`, `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py` afterwards. `keys.md` and `extensions-engine.md` are both capped pages; re-measure rather than trusting a word count quoted in an older ticket.

## TODO

- Change the one condition in `Compiler.IsOrderUnique` and rewrite its remark: it should now state the rule (a non-sparse key tells two rows apart, policed or not) and cite `docs/reference/tags.md`, keeping whatever of the existing remark still earns its place and dropping the whole tag-versus-flag paragraph with the read it explained.
- Add the accepted-tradeoff `NOTE:` at `NativeTable.AccessPaths` and update the sentence there that says an unenforced key "does not" tell two rows apart - it does; what the device does is decline to depend on it.
- Rewrite the reachability paragraph at `SortTableBase.InternalOpen` (`OrderTables.cs:163`).
- Reword the `Compiler.IsOrderUnique` clause in the `DDLNodes.AlterKeys` remark (`DDLNodes.cs:1403`).
- Rewrite the `TestUnenforcedKeyDuplicates` block and its comment in `Orders.d4`; correct the one stale sentence in the `TestUnenforcedKey` comment above it. If that script's `coverage-manifest.json` note names what it covers, update it.
- Edit `tickets/backlog/debt-key-inference-drops-whether-a-key-is-policed`: the two sentences that name `Compiler.IsOrderUnique` as this work's first reader and as what returns to the flag.
- Supersede the two migration-notes entries; correct K60 and K61.
- Preserve each source file's tabs, CRLF and byte-order-mark state. `Compiler.cs`, `NativeTable.cs` and `OrderTables.cs` have no byte-order mark; `Orders.d4` and the Markdown pages keep whatever they have.
- Build (`dotnet build Dataphor.slnx`), then the targeted tests only: `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Tables|Name=TestSargabilityWithConversion|Name=Browse|Name=Sorts|Name=Cursors|Name=Aggregates|Name=AggregateOperators|Name=ScanTable|Name=NodeOptimization"`. Name the filter in the handoff. Review widens it; the full suite is CI's.
