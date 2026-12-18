description: A table can tell the server not to check one of its uniqueness rules, promising that the application keeps the values unique itself. The server now relies on that promise when it sorts, so the extra sorting it used to add has been removed. Where an application breaks its own promise, a read the server has to sort for itself is refused by name instead of answering.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Data/NativeTable.cs, src/engine/DAE/Runtime.Data/OrderTables.cs, src/engine/DAE/Runtime.Instructions/DDLNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-language/keys.md, docs/migration-notes/extensions-engine.md, docs/modernization-plan/known-defects.md, tools/docs-migration-notes/pages.tsv, tickets/backlog/debt-key-inference-drops-whether-a-key-is-policed.md
difficulty: hard
----
Decided by the repository owner, 2026-12-18: "Let's assume that the underlying uniqueness will be enforced, otherwise there is no point for the declaration. Align around that." `docs/reference/tags.md` says so in its `Enforced` section - that edit landed before this ticket - and this is the code change that makes the engine behave that way.

## The whole behavioural change, in one condition

`Compiler.IsOrderUnique` (`src/engine/DAE/Compiling/Compiler.cs:3678`) stopped reading the `DAE.Enforced` tag:

```
if (!key.IsSparse && OrderIncludesKey(plan, order, key))
```

That is the only line in the diff that changes what the engine does. `Compiler.EnsureOrderUnique` therefore stops appending the clustering key to an order over an unenforced key's columns, and a plan node over those columns carries the order the statement asked for and nothing more. Everything else in the diff is a comment, a document, the one rewritten test block, or the manifest note beside it.

## The one thing to push on

The blocked ticket also proposed making the **storage** rely on the promise - keying the in-memory device's internal index on such a key directly instead of on the key's order completed with the clustering key (`NativeTable.AccessPaths`, `src/engine/DAE/Runtime.Data/NativeTable.cs:214`). **That half was declined and is recorded as an accepted-tradeoff `NOTE:` at that site.** The owner's sentence can be read as asking for it, so a reviewer should weigh the argument rather than accept it:

- `tests/libraries/TestFramework.Coverage.Scripts/Documents/TestSargabilityWithConversion.d4` is an Alphora coverage script from 2009 that this port inherited unaltered. Its header states, as one of the things it verifies, that *the internal index created to support an unenforced key is created non-unique, and that deferred transition constraints can be used to enforce an alternate key at transaction boundaries*. Its body swaps two rows' values for such a key inside one transaction, with a transition constraint policing the same columns at the boundary - an intermediate state holding a duplicate, which only a non-unique index tolerates.
- The project rule is that an existing D4 test script's expectations are the record of correct behaviour and are never edited to make a change pass.
- Measured (by the plan stage, 2026-12-18 at `6b1c32d7`): with **both** predicates changed, `Orders`, `Tables` and `TestSargabilityWithConversion` all fail. With only `IsOrderUnique` changed, the whole suite passes but for the one `Orders` block this ticket rewrote.
- The asymmetry costs the compiler nothing: storage that keeps *more* order than it must can never make a reliance on less of it wrong.

If a reviewer disagrees, the disagreement is with the 2009 script's header and belongs in a ticket that withdraws the deferred-enforcement pattern - which is exactly the revisit condition the `NOTE:` names.

## What an application sees, measured here

All measured 2026-12-18 through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` over a copied `Libraries` folder, before/after being this build against a HEAD (`4706cf85`) build of `src/engine/DAE` swapped into the layout. Table: `create table T in System.Temp { A : Byte, U : Byte, N : String, key { A }, key { U } tags { DAE.Enforced = "false" } }`, three rows, promise kept.

| Expression | Order advertised before | After |
|---|---|---|
| `T order by { U }` (served by the device's own tree) | `order { U asc, A asc }` | `order { U asc, A asc }` - **unchanged** |
| `(T where A > 0) order by { U }` (engine sorts) | `order { U asc, A asc }` | `order { U asc }` |
| `T browse by { U }` | printed `browse by { .U asc, .A asc }`, order `{ U asc, A asc }` | printed `browse by { .U asc }`, order `{ U asc }` |
| `Concat(N from T order by { U })` | answers, with the compiler warning *Order specified for order-dependent aggregate operator invocation "System.Concat" must include some key of the source expression* | answers, no warning |

**This corrects the implement ticket, which a reviewer should not trust on this point.** It claimed `T order by { U }` would advertise `order { U asc }` after the change. It does not: the in-memory device advertises the *completed* order as its access path whatever the compiler relies on, so an `OrderNode` the device serves reports the device's order. Only an order the engine produces itself gets shorter. The migration note states the measured version, not the predicted one. The plan stage measured through a swapped-assembly worktree as well, so the discrepancy is a difference in what was being read rather than in the build - but the published claim is the one measured here.

Where the promise is **broken** (four rows, two sharing a `U` value), measured through the rewritten coverage block: the rows are still accepted, `T order by { U }` still answers `1234`, and `T browse by { U }` and `(T where A > 0) order by { U }` are each refused with error 104242. That refusal is what `name-the-key-a-duplicate-row-breaks` (now complete) put in `NativeTable.DuplicateKeyError` for a buffer with no name an application could look up; this ticket is what first reaches that branch through a sort, so pinning it was this ticket's job.

## The test expectations that were deliberately changed

**This is the one place the project's "never edit an expected value in an existing D4 test script" rule is suspended, and the authorisation is this ticket.** The `TestUnenforcedKeyDuplicates` block of `tests/libraries/TestFramework.Coverage.Scripts/Documents/Orders.d4` was the reproduction of `bug-sorting-by-an-unenforced-key-column-fails`, whose expectations were this port's own reading of a question the owner has now settled the other way. The block was rewritten, not edited to pass: it now asserts

- the four rows, two of them tied on `U`, are **accepted**;
- `select TestUnenforcedKeyDuplicates order by { U }` is still supported by `System.Temp` (`CheckSupported`) and still gives the sequence `1234`, written out through a cursor;
- `(TestUnenforcedKeyDuplicates where A > 0) order by { U }` is **refused** with error 104242 (`CheckErrorCode`, so the code is asserted and not the message);
- `TestUnenforcedKeyDuplicates browse by { U }` is **refused** the same way.

The `TestUnenforcedKey` block above it (promise kept) passes with every assertion unchanged; only one stale sentence of its comment was corrected - the completion of its order now comes from the device's access path rather than from the compiler. The `coverage-manifest.json` note for `Orders` was updated to describe what the block now covers.

No other test was added. The catalog's hundred-odd unenforced keys are exercised by every case in the suite (each builds a catalog); the vanished aggregate warning is a warning rather than a result; and the order a cursor descriptor advertises was pinned by nothing before.

## What to check, and how

Build first (`dotnet build Dataphor.slnx`), then **one ring wider than the implement set, run once**:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "Name=Orders|Name=Tables|Name=TestSargabilityWithConversion|Name=Browse|Name=Sorts|Name=Cursors|Name=Aggregates|Name=AggregateOperators|Name=ScanTable|Name=NodeOptimization|Name=JoinKeyInference|Name=SystemCatalog|Name=SystemCatalogOperators|Name=DeferredConstraintsWithKeys|Name=KeyAffectingUpdate"
```

The implement stage ran the first ten of those (10 passed, 0 failed, ~30 s) after a clean build (0 errors). The five added names are the regression ring, each verified to name a script in `coverage-manifest.json`: what each join infers for a key, the two catalog scripts (every catalog key carries the tag, so the catalog is the widest blast radius this change has), the deferred-enforcement pattern the declined half would have broken, and an update that moves a row onto a key another row holds. The part commands are not warranted here - the change touches neither the build nor anything every script goes through.

Worth reading rather than running:

- the accepted-tradeoff `NOTE:` at `NativeTable.cs:203` and the sentence above it;
- the rewritten reachability paragraph at `SortTableBase.InternalOpen` (`OrderTables.cs:170`) - the partial-order condition it used to call unreachable is now reachable exactly where an application breaks its promise, and that paragraph says so;
- the reworded clause in the `AlterKeys` remark (`DDLNodes.cs:1403`) - the statement order is unchanged; only the reason for it is restated, since the compiler may now read a table in any non-sparse key, policed or not, and what keeps the row check honest is `ValidateKeyOverExistingRows` taking the key out;
- whether the `IsOrderUnique` remark earns its two paragraphs.

## Known gaps, stated rather than papered over

- **No SQL device was exercised.** A SQL device keeps no unique index for an unpoliced key, so such a table really can hold rows that break the promise, and a sort or browse by those columns will now refuse them. There is no database server in this environment, so that is reasoned and is written into the migration note as reasoned. The `DeviceTranslationGoldenTests` fixture covers what SQL a device *emits*, which this change does not touch.
- **The vanished aggregate warning is pinned by nothing.** It was measured gone (table above) and is recorded in the migration note; no test asserts a warning's absence.
- **`debt-key-inference-drops-whether-a-key-is-policed` lost its motivating reader.** `Compiler.IsOrderUnique` now reads neither the tag nor `Schema.Key.Enforced`. That backlog ticket was edited in this commit: the readers that remain are `NativeTable.AccessPaths`, only ever asked about a base table's own keys, and the `Keys` catalog operator, which cannot be reached yet. The case for the work is weaker, not gone - a reviewer may think it should be re-triaged, which is a backlog-gardening call rather than this ticket's.
- **K60 and K61 in `docs/modernization-plan/known-defects.md` were corrected, not re-rowed.** K61's prediction that answering this decision would bring the seek back is wrong, and its closing sentence now says so with the measurement; `debt-a-seek-needs-a-condition-per-claimed-column` stays in force and its own migration note stays accurate.

## Documentation

- `docs/migration-notes/d4-language/keys.md` - a new entry superseding the second one on that page, following the page set's convention (a new row saying what it supersedes, the old row left in place). Page measured 2,937 words against the 4,000 cap.
- `docs/migration-notes/extensions-engine.md` - a new entry superseding the `Compiler.IsOrderUnique` one at line 25, which was wrong in both directions. Page measured 3,849 words; it is the tightest page in the set, which is why that entry is short.
- `tools/docs-migration-notes/pages.tsv` - a line for each new entry; the README's quoted entry count was 3 stale and is now 386.
- `python tools/docs-migration-notes/check_notes.py` (0 errors), `check_size.py` (0 over the limit) and `check_links.py` (0 errors) all run clean.
