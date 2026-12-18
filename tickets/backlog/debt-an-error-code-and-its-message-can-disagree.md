description: Four of the engine's error numbers are each shared by two different errors, so one of the pair reports the other's wording - in one case an error about a cloning failure reads as an internal failure of an unrelated part of the engine. Nothing checks that an error number and its wording belong together.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/CompilerException.cs, src/engine/DAE/Compiling/CompilerException.resx, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Streams/StreamsException.cs, src/engine/DAE/Streams/StreamsException.resx, src/engine/DAE/Compiling/Compiler.cs
repro: static
severity: edge-case
likelihood: unusual
tradeoffs: Two of the four pairs are unreachable - no code raises either member - and the other two are a warning and a seldom-met compile error, so the whole user-visible effect today is two pieces of wrong wording; against that, correcting a shared number changes the number an application's handler tests, which is the compatibility surface the project protects most carefully.
----
## The invariant nobody checks

Every error the engine raises is a member of some `Codes` enumeration whose value is the error number, with the wording held under that number in the `.resx` beside it and repeated in the member's own documentation comment. Three records of one fact, and nothing compares them. Where two members of one enumeration are given the same number, the second reports the first's wording, the second's own wording is unreachable, and the number an application's handler tests is not the one the member's documentation promises.

Measured 2026-12-18 by reading every `public enum Codes` under `src/` and `libraries/` and ignoring commented-out members: **four** such pairs, no other disagreement between a member's documentation comment and its value. In every case the number the documentation comment names is free, and the `.resx` already holds that member's own wording under it:

| Enumeration | Member | Has | Should have | Reports instead |
|---|---|---|---|---|
| `CompilerException.Codes` | `InvalidExplodeExpressionOrder` | 105269 | 105270 | *Explode expression must specify an order by clause if it includes a level or sequence column.* |
| `CompilerException.Codes` | `OperatorAlreadyAttachedToColumnEvent` | 105283 | 105284 | *The operator "{0}" is already attached to the "{1}" event of object "{2}".* |
| `RuntimeException.Codes` | `DDLNodeCannotBeCloned` | 104116 | 104163 | *Internal Error: AggregateTable.TargetScan does not contain newly inserted row.* |
| `StreamsException.Codes` | `InvalidRowStream` | 112106 | 112105 | *Display accessors cannot be used to set the AValue of a stream conveyor.* |

The last row is the one that shows why the documentation comment is not the authority: there the comment agrees with the wrong value, and only the `.resx` - which holds *Invalid row stream.* under 112105 and nothing else that fits - says where the member belongs. Whoever takes this reads all three records for each pair rather than trusting the comment.

Two of the four are raised by code today, both in `src/engine/DAE/Compiling/Compiler.cs`:

- `InvalidExplodeExpressionOrder` (line 15144) is the warning an `explode` expression with a level or sequence column draws when its `order by` clause cannot tell the source's rows apart. It reports the neighbouring warning's wording, which is about a *missing* `order by` clause - the opposite complaint - so a reader told to add the clause they already wrote.
- `OperatorAlreadyAttachedToColumnEvent` (line 10926) refuses a second handler attached to a column's event. Its own wording names the column and its table; the wording it reports names an object, so the table name is dropped and the column is presented as the object.

`DDLNodeCannotBeCloned` and both stream members are raised by nothing anywhere in the tree, so those two pairs are dormant - but a `DDLNodeCannotBeCloned` that ever is raised reports an internal failure of the aggregate machinery, which would send whoever reads it to the wrong part of the engine entirely.

## Why a check and not four edits

Four edits leave the fifth pair, whenever someone adds a member by copying the line above it and forgetting to raise the number - which is how all four of these read. The invariant is cheap to assert and should be asserted for every enumeration at once: **within one `Codes` enumeration, every member has a distinct value; that value has an entry in the `.resx` beside it; and the member's documentation comment names that same value.** The precedent for where such a check lives is `tools/` - `tools/docs-migration-notes/check_notes.py`, `tools/path-hygiene-check` and `tools/docs-size-check` are each a standard-library Python checker run by a GitHub workflow - and a C# test in `tests/DAE.Server.Tests` reflecting over the `Codes` types is the alternative. Either is acceptable; the check is the deliverable and the four corrections follow from it.

## What the corrections owe

Correcting a shared number changes the number an application's handler tests for one error of each pair, which `tickets/rules/10-dataphor.md` lists among the surfaces that may not move without a ticket saying so explicitly. **This ticket is that authorisation**, for these four members and no others. It owes a migration-notes entry in the same commit on `docs/migration-notes/d4-language.md`, which is the page that keeps the error codes an application's handlers test - naming the old and new number of each corrected member, so that a handler written against the old number can be found by grepping for it. The two reachable ones also owe a test each: `CheckErrorCode` in the coverage scripts asserts a numeric code and fails where its wording is missing from the message table, which is the lowest layer that shows either.

`docs/migration-notes/d4-language/keys.md` names this ticket, in the entry about what an unenforced key promises: that entry declines to quote the explode warning's text because the text is this ticket's defect.
