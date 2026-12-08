description: A statement that creates a table can give named settings to the table's keys and its sort orders, and a statement that decorates a query can create a cross-reference with settings of its own; changing one of those settings afterwards quietly rewrote the statement itself. Each of those three now gets its own copy of the settings, so running the same statement a second time creates what it says again instead of building the wrong thing or, for the cross-reference, failing outright.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/AdornNode.cs, tests/DAE.Server.Tests/CreateStatementTagRerunTest.cs, docs/migration-notes/d4-language/printed-and-scripted-d4.md, tools/docs-migration-notes/pages.tsv, tickets/backlog/debt-compiling-a-statement-must-not-change-the-statement.md
repro: verified
----
## What changed

A D4 object can carry *tags* - named string settings written with the statement that creates it. Three compiler create sites handed the object they built the **statement's own** tag collection instead of a copy, so object and statement shared one collection and an alteration of the object edited the create statement's parse tree. Each site now takes a copy, with the same `== null ? null : .Copy()` idiom the eleven sites of `bug-altered-tags-rewrite-the-create-statement` use:

- `Compiler.CompileKeyDefinition` (`src/engine/DAE/Compiling/Compiler.cs:3208`) - a table's key.
- `Compiler.CompileOrderColumnDefinitions` (`:3445`) - a table's sort order.
- `AdornNode.DetermineDataType` (`src/engine/DAE/Runtime.Instructions/AdornNode.cs:389`) - a reference an `adorn` clause creates.

Three single-line changes, nothing else in the production code. **The order of the two arguments matters and is deliberate**: `plan.GetObjectID(...)` is evaluated first (C# evaluates arguments left to right) and it *removes* a `DAE.ObjectID` tag from the collection it is handed, which is the one edit of the statement the compiler is allowed to make. Copying before that call would leave the tag in the statement and the next run of it would hand a second live object an identifier the first one holds. The ticket's prose explains this at length; the code does not, because the eleven existing sites are written the same way and the invariant is stated once at `Schema.Object.MetaData` and in `docs/architecture/catalog-and-store.md`.

No architecture page was edited: `docs/architecture/catalog-and-store.md` ("Metadata and class definitions") already says the invariant is held "at the compiler's create sites", and this change makes that true for keys, orders and an adorn's reference rather than changing what it says.

## How to see it working

Every arm below was run both ways: with the fix (all green) and with the three production lines reverted (all four new cases fail, the pre-existing case still passes). That reversal is the evidence the tests reproduce the defect rather than merely describing it, and the failures were:

- key: live key's `Frontend.Title` came back `"Altered"`, expected `"Own"`.
- order: same, `"Altered"` vs `"Own"`.
- adorn reference: `CompilerException` out of `AdornNode.DetermineDataType` on the second `plan.Execute` - the hard failure, not a wrong value.
- deprecation characterization: the recompile reported 0 deprecation warnings where it now reports 1.

The route that shows all of this is a statement plan the caller **prepares and executes twice**, which is what a client and the Dataphor IDE do. A loop or the same text executed twice does not show it; the existing fixture's class remarks say why.

## Tests

All four are new `[Test]` cases in `tests/DAE.Server.Tests/CreateStatementTagRerunTest.cs`, beside the pre-existing catalog-object case, plus three small private helpers (`KeyOn`, `OrderOn`, `DeprecationWarningCount`).

| Test | What it pins |
|---|---|
| `TestPreparedCreateStatementExecutedAgainAppliesItsOwnKeyTags` | A `key { ID } tags { Frontend.Title = "Own" }` altered to `"Altered"` and the table dropped: the second execution's key, and the create script the catalog emits, both read `"Own"`. |
| `TestPreparedCreateStatementExecutedAgainAppliesItsOwnOrderTags` | The same over `order { ID } tags { ... }` and `alter order { ID } alter tags { ... }`. |
| `TestPreparedAdornCreatingAndAlteringAReferenceExecutesAgain` | An `adorn` that creates a reference with two tags and drops one of them off that same reference, in one clause: the second execution of the prepared plan **succeeds**, and the reference keeps `Frontend.Priority` and has lost `Frontend.Title`. This is the arm that failed outright, and it has a remark saying so. |
| `TestPreparedCreateStatementReportsADeprecatedKeyTagOnEachCompile` | The one behaviour this fix *changes*: a key written `tags { Storage.IsClustered = "true" }` reports the deprecation warning on the prepare **and** on the recompile (one each), while the live key still carries `DAE.IsClustered = "true"` and no `Storage.IsClustered`. |

That last one was listed as optional in the implement ticket, on the condition that it could be written through the public plan interface. It can: `IServerPlan.Messages` is public (`src/engine/DAE/CLI.cs:678`), and `ServerPlan.SwapCompilation` replaces the whole `Plan`, so after a recompile `Messages` holds the *new* compilation's messages and nothing accumulates. So it is written, not skipped. It exists because the repeated warning is an accepted tradeoff already recorded in a `NOTE:` above `Compiler.GetEnforced` (`Compiler.cs:3157`), and without a test the next pass can "fix" the repeated warning straight back into a statement edit.

The two tag-value arms match an order by its **leading** columns, not by equality, because a declared order that is not already unique is completed with the clustering key's columns (`EnsureOrderUnique`). The probes use `order { ID }` on a table keyed `{ID}`, so nothing is appended in practice, but `OrderOn` is written for the general case.

## What was run

Build first: `dotnet build Dataphor.slnx` - succeeded, 0 errors (the pre-existing warning count is unchanged at 204).

Targeted tests, all against `tests/DAE.Server.Tests/DAE.Server.Tests.csproj` with `--no-build`:

- `--filter "FullyQualifiedName~CreateStatementTagRerunTest"` - 5 passed, 0.2 s. The four new arms and the pre-existing one.
- `--filter "FullyQualifiedName~FrontendDerivationGoldenTest|FullyQualifiedName~CatalogRollbackSnapshotTest|FullyQualifiedName~DeviceClassAttribute|FullyQualifiedName~ViewTagPrecedence|FullyQualifiedName~HeldPlanStaleness"` - 121 passed, 36 s. The golden derived forms are the regression check that matters, because a key's and an order's tags reach form derivation; the other four fixtures are this defect class's siblings. No golden was regenerated and none needed to be.
- `--filter "Name~Tables|Name~Views|Name~References|Name~Derivation" --logger "console;verbosity=normal"` - 48 passed, 3 skipped, 65 s. The D4 coverage scripts for the three engine areas the diff touches. (The ticket wrote these as `FullyQualifiedName~`; `Name~` is the spelling the root `AGENTS.md` uses for coverage scripts and it matched the same set and counts.)

No test was skipped, loosened or disabled, and no pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

## Docs and board bookkeeping

`docs/migration-notes/d4-language/printed-and-scripted-d4.md:13` - the existing row for this behaviour was **edited**, not duplicated, in three ways the implement ticket set out: the "Nor are the tags on a table's keys and its sort orders" sentence is gone and the covered list gains keys, sort orders and an adorn's reference; the adorn arm gets its own sentence saying it was a hard failure (`CompilerException` 'Tag "..." not found.' / 'Duplicate tag name "..."') and now is not; and the deprecation sentence now names `Storage.IsClustered` and `Storage.IsSparse` beside `Storage.Enforced`. `Look for` gains those two tag names and `adorn`; `What to do` gains a line about dropping a workaround. The page is 1,938 words of its 4,000 cap.

`tools/docs-migration-notes/pages.tsv:24` - the entry's key is the SHA-1 of its `Change` cell, so editing the cell changed the key; the line now reads `b0690548cc65`. `python tools/docs-migration-notes/check_notes.py` exits 0 (257 entries, 19 pages) and `python tools/docs-size-check/check_size.py` exits 0 (43 files, 0 over).

`tickets/backlog/debt-compiling-a-statement-must-not-change-the-statement.md` - the keys-and-orders instance moved out of "The instances still open" and into the list of passes that have fixed a case, with its `adorn` arm noted as the second case to fail outright. Its other three open instances are untouched in substance; two stale counts that this ticket's own fix stage made wrong were corrected ("the two instances above" → three, and the same in `tradeoffs:`), and the row-constraint paragraph's dangling "the keys-and-orders ticket above" now points at the fix list.

## Known gaps, for the reviewer

- **The `NOTE:` above `Compiler.GetEnforced` is still a slight over-claim, deliberately.** It says the deprecated-tag helpers rewrite "the collection they are handed, which at a create statement is now the object's copy rather than the statement's own tags". That is now true for a key and an order, and for a transition constraint, but **not** for a row constraint: `CompileRowConstraint` (`Compiler.cs:3613`) still calls `GetEnforced` on the statement's collection. That is a separate open instance in the debt ticket above, with a different fix (change which collection the call is handed), and the implement ticket said in terms not to add a second `NOTE:` or to touch this one's text. Flagging it so the reviewer does not read the remaining inaccuracy as an oversight.
- **The invariant is not yet guarded.** Nothing checks that compiling a statement leaves the statement alone; this is the fifth instance found by hand. `debt-compiling-a-statement-must-not-change-the-statement` is the ticket for the general check and now lists three remaining instances.
- **The adorn arm's assertion is on the live reference, not on an emitted script.** The two tag-value arms assert on both the live object and `Script(...)`, as the pre-existing case does; the adorn arm asserts that the second execution *succeeds* and on the live reference's tags, because the thing that was broken there was the compile, not a value. If the reviewer wants the emitted-script half of that arm too, it is a cheap addition - but read what `Script` returns for a view's adorn clause first rather than assuming the spelling.
- **Nothing was measured about cost.** The three `Copy()` calls happen once per key, order and adorn-reference at compile time; no profiling was done and none seemed warranted, since the eleven sibling sites took the same copy with no reported effect.

## Source hygiene

`Compiler.cs` and `AdornNode.cs` have no byte-order mark; `CreateStatementTagRerunTest.cs` has one. All three are CRLF with tabs, and all three were written back in that state - the diffs are three single lines and one block insertion, with no whole-file churn. `pages.tsv` is CRLF; the backlog ticket and the migration-note page are LF, as they were.
