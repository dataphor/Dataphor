description: Dataphor ships built-in queries that report what identifies a row of a table, what sequences it can be read in, and how it relates to other tables. Asked about a query's result rather than a stored table, six of them failed with an internal error that named nothing; they answer again.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/TableNode.cs, src/engine/DAE/Runtime.Instructions/ExtendNode.cs, src/engine/DAE/Runtime.Instructions/CatalogNodes.cs, src/engine/DAE/Schema/TableVar.cs, src/engine/DAE/Schema/Schema.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Server/ServerProcess.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/SystemCatalogOperators.d4, docs/migration-notes/extensions-engine.md, docs/migration-notes/d4-language/keys.md
repro: verified
difficulty: medium
----
## What was wrong, and what changed

Six catalog operators - `Keys`, `KeyColumns`, `Orders`, `OrderColumns`, `References` and `ReferenceColumns` - build a result table variable identified by the catalog identifier of the thing they report, then insert one row per key, order, reference or column. Over a *derived* table variable the things they report carried `Schema.Object.UnassignedID` (zero), so every row carried the same identifier and the second insert raised `Internal Index Error: "Duplicate key violation."`.

The fix numbers them, which is what every other node that builds a key or an order for its own result already does. Three sites changed, plus one result key:

- **`TableNode.CopyKey`, `CopyKeys`, `CopyPreservedKeys`, `CopyOrder`, `CopyOrders`, `CopyPreservedOrders`** take `Plan plan` as their first argument and allocate from `plan.GetNextObjectID()`. 67 call sites in 13 files under `src/engine/DAE/Runtime.Instructions/`; every one of them is inside a `Determine...(Plan plan)` method whose parameter is spelled `plan`, so the rewrite was mechanical.
- **`ExtendNode`'s key products** are numbered where they *land* on `TableVar.Keys`, not in `KeyProduct` - which builds one intermediate product per column of the source key and discards all but the last. `Schema.Key.ID` has no setter, so the key that lands is constructed with `new Schema.Key(plan.GetNextObjectID())` and the product's columns copied onto it.
- **`Schema.TableVar.CopyReferences`** takes `Plan plan` and numbers each `Schema.DerivedReference`. Three callers: `Compiler.cs:4742` (`plan`), `Compiler.cs:4816` (`localPlan`) and `ServerProcess.cs:1119` (`plan`).
- **`KeyColumnsNode`** identifies its result by `{ Key_ID, Column_Name }` rather than `{ Key_ID, Column_ID }`, because a derived table variable's columns stay unnumbered (`Schema.TableVarColumn.Inherit(int)` records why) and `Column_ID` is zero for every column of one. `Column_ID` is still in the heading and still reported; the visible change is that rows come out alphabetically within each key rather than in declaration order.

Comments the change falsified were replaced at four sites: the `NOTE` above `TableNode.CopyKey`, the two notes in `ExtendNode`, the remarks on `Schema.Object.UnassignedID` (`Schema.cs:229` - the clause saying a relational operator's result table variable is built where no plan is in reach), and the `NOTE`s above the `Schema.Key` and `Schema.Order` constructors. A sentence was added to `TableVarColumn.Inherit(int)`'s remarks, which `KeyColumnsNode` now reads a consequence of.

### One deliberate departure from the ticket

The ticket said to build `InternalClone`'s order as `new Schema.Order(Schema.Object.UnassignedID, _order)`. That constructor copies the columns but **not** `IsInherited` or the inherited metadata, which `CopyOrder` sets - a silent behaviour change in a ticket about identifiers. Instead `CopyOrder` was split: the protected `CopyOrder(Plan, Schema.Order)` delegates to a private `CopyOrder(int iD, Schema.Order)` holding the original body, and `InternalClone` calls the latter with `UnassignedID`. Behaviour at that site is exactly what it was; the comment there says why it is the one unnumbered caller. **Worth a reviewer's eye**: whether the private id-taking overload is the right shape, or whether `InternalClone` should instead be reached by a plan some other way.

## Measurements

| What | Before | After |
|---|---|---|
| First key of the first two-key `System.Temp` table after engine start, fresh instance directory | `2291` (the ticket's figure, not re-measured here) | `2381`, stable across two fresh directories |
| Identifiers a representative relational statement consumes | not measured | **39** (20 runs of `Count(((M1 where A > 0) join N1) over { A, B, C })` cost 780, after subtracting the 38 the surrounding `create table` and probe cost; fresh instance) |

The generator's exhaustion tripwire (`src/engine/DAE/Schema/ObjectIDGenerator.cs`) estimates "at the few dozen identifiers a statement consumes it needs on the order of a hundred million statements in one catalog". **That estimate still holds**: 39 is still a few dozen, and `Int32.MaxValue / 39` is about 55 million - the same order of magnitude. Not re-filed; `bug-object-id-counter-is-process-wide` still weighs it.

Engine start-up now spends 90 more identifiers, so **the identifiers of an engine's built-in objects move again** - the consequence `engine-object-id-keys-and-orders` already recorded, and the existing `extensions-catalog.md` row about `Schema.Key`, `Schema.Order` and `CopyTableVar` already says a catalog store written by an earlier 4.0 build must be rebuilt from its scripts. No new row for that.

## Every arm, measured after the fix

Run through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process`, over the ticket's own table shapes. All six that failed now answer, and the two that already worked still do:

| What was run | Answer |
|---|---|
| `Keys(TM)` | 2 |
| `Keys(TM where A > 0)` | 2 |
| `Keys(TM over { A, U })` | 2 |
| `Keys(TM add { 1 X })` | 2 (the arm the ticket's prototype did not cover) |
| `Keys(TM rename { A AA, U UU })` | 2 |
| `KeyColumns(TQ where A > 0)` | 2, with distinct `Column_Name` and `Column_ID` zero for both - the arm that settles why the result cannot be keyed on `Column_ID` |
| `Orders(T2 where A > 0)` | 2 |
| `OrderColumns(T2 where A > 0)` | 3 |
| `References(TC)` | 2 |
| `References(VC)` | 2 |
| `ReferenceColumns(VC)` | 2 |

## The reproduction

Appended to `tests/libraries/TestFramework.Coverage.Scripts/Documents/SystemCatalogOperators.d4` - the coverage script that already exercises these operators over a catalog table. It is already `"status": "pass"` in `tests/DAE.Server.Tests/coverage-manifest.json`, so the manifest needed no change. 53 lines, eleven assertions with row counts rather than bare `select`s, so an operator that answers *something* other than one row per key, order or reference column still fails:

| Assertion | What it pins |
|---|---|
| `Keys(SCOKeys)` = 2 | the stored-table baseline the derived arms are read against |
| `Keys(SCOKeys where A > 0)` = 2 | `CopyKeys` through a restriction |
| `Keys(SCOKeys over { A, B })` = 1 | `CopyPreservedKeys` through a projection: the two-column key is preserved, the one-column key over a dropped column is not |
| `Keys(SCOKeys add { 1 X })` = 2 | `ExtendNode`'s key products |
| `KeyColumns(SCOKeys where A > 0)` = 3 | `A` and `B` of the two-column key, `U` of the one-column key - the arm that fails with a single key as soon as that key has two columns |
| `Orders(SCOKeys where A > 0)` = 2 | `CopyOrders` through a restriction |
| `OrderColumns(SCOKeys where A > 0)` = 3 | `B`, then `A` and `B` |
| `References(SCOChild)` = 2 | the stored-table baseline for references |
| `References(SCOView)` = 2 | `Schema.TableVar.CopyReferences` onto a view |
| `ReferenceColumns(SCOView)` = 2 | one source column per inherited reference |

Each expected value was checked against the relational semantics of its shape rather than read off the run: the restriction preserves both declared keys, the projection preserves only the key whose columns survive, the extension preserves both, and `SCOKeys` declares `order { B }` and `order { A, B }` whose clustering order coincides with one of them. The parent and child for the reference arms are **stored** tables rather than `System.Temp` ones, because a view's references come from a different path (inference from the view's expression at compile time) than a relational operator's result does. The script drops everything it creates.

**Known gap, for the reviewer:** the reproduction was verified to pass after the fix, and each failing arm was verified to fail at HEAD *individually* through the in-process engine (the table above, measured before the fix was written) - but the appended script as a whole was not re-run against an unpatched build. The ticket records that this shape was checked against HEAD and that the first derived assertion fails there.

## Tests run

Per the project's implement-stage rule, targeted only - no part command, no regression run.

- `dotnet build Dataphor.slnx` - succeeded, 0 errors, 203 warnings (all pre-existing `CA1416` and friends).
- `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=SystemCatalogOperators|Name=SystemCatalog|Name=Orders|Name=Sorts|Name=JoinKeyInference|Name=References|Name=Views|Name=ViewDependencies|Name=SerializationViews|Name=SerializationReferences|Name=NodeOptimization|Name=TestProject|Name=SemiTables|Name=PlanCache"` - **14 passed, 2 skipped, 1 m 8 s**. The two skipped are `SerializationReferences` and `ViewDependencies`, both `"status": "known-failure"` in the coverage manifest under `test-pre-3-1-scripts-policy`; not this change's.
- `dotnet test tests/DAE.Server.Tests --no-build -- "NUnit.Where=class =~ '^Alphora\.Dataphor\.DAE\.Server\.Tests\.(Catalog|StoreRebuild|Schema)'"` - **146 passed, 2 m 30 s**. `StoreRebuildWorkflowTest` is the fixture that pins an engine numbering its built-in objects the same way on every start, which is the one that matters most to a change that moves those numbers.
- `python tools/docs-migration-notes/check_notes.py` - 345 entries on 34 pages, 0 errors. `python -m unittest discover -s tools/docs-migration-notes` - 9 tests, OK.
- `python tools/docs-size-check/check_size.py` - 63 files, 0 over the limit.
- `python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt` - 4,300 links, 0 errors.

No pre-existing failures surfaced, so no `tickets/.pre-existing-error.md` was written.

**What review should widen to**, per the project's review rule: the diff reaches every relational node (restrict, project, join, order, quota, adorn, extend, aggregate, union, difference, explode) plus the catalog nodes and view compilation, so the fixtures above together with the other `Schema.*` and `Catalog*` fixtures and the relational coverage scripts. This is **not** one of the "cuts across everything" cases that calls for the part commands: no build or test infrastructure, and no lexer, parser or compiler path that every script goes through.

## Review findings

- **A ticket-named approach was not taken, deliberately.** The ticket said to build `InternalClone`'s order with `new Schema.Order(Schema.Object.UnassignedID, _order)`; that constructor drops `IsInherited` and the inherited metadata, so `CopyOrder` was split into a plan-taking overload and a private id-taking one instead, preserving that site exactly. See *One deliberate departure* above.
- **Two open backlog tickets quote lines this change rewrote**, neither claiming the same defect, neither edited here. `debt-key-inference-drops-whether-a-key-is-policed` already anticipates the signature change in its own body and says to expect the signature rather than the body to have moved - nothing to do. `debt-a-seek-needs-a-condition-per-claimed-column` quotes `Order = CopyOrder(SourceNode.Order);` in an analysis block, which is now `CopyOrder(plan, SourceNode.Order)` - a one-token drift a reader will absorb.
- **`docs/migration-notes/d4-language.md` was split**, because the new `KeyColumns` entry put it 69 words over the 4,000-word cap and the record's rule forbids cutting an entry down to fit. The three entries about what identifies a row - the keys a `create table ... from` copies, what an unenforced `key` clause promises, and what `KeyColumns` answers - moved to a new child page `docs/migration-notes/d4-language/keys.md`, linked from `docs/migration-notes.md` and `docs/README.md`, with their `pages.tsv` lines moved; none of the three held a link, so none needed re-keying. Parent 3,395 words, child 775. The split is recorded in `tools/docs-migration-notes/README.md`, whose stale entry and page counts (340 over 33) were re-measured to 345 over 34 in the same pass.
- **Tripwire, parked where it already lives:** nothing was added to `src/engine/DAE/Schema/ObjectIDGenerator.cs`. Its remarks already carry the identifier-exhaustion tripwire and its estimate, and this change re-measured that estimate rather than re-filing it - 39 identifiers per representative statement, so "on the order of a hundred million statements" still holds. Noted here because the code already says it.
- `tools/docs-migration-notes/pages.tsv` carries one lone LF in the working tree, on a line about `SubString` and `Remove` that this change never touched. Pre-existing and harmless (`core.autocrlf` is `true`, so the stored blob is LF either way); flagged so it is not mistaken for line-ending damage from this diff. `git diff --stat` and `git diff --ignore-cr-at-eol --stat` agree exactly across all 27 files.
