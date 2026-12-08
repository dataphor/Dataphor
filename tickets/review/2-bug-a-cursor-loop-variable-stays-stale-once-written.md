description: A script that walks the rows of a table and changes the loop variable inside the loop now reads the next row on the next turn, instead of silently reading the changed value and processing the wrong row for the rest of the loop.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/ListNodes.cs, tests/DAE.Server.Tests/AssignmentValueOwnershipSlotTest.cs, docs/migration-notes/d4-values.md, docs/migration-notes/extensions-engine/value-ownership.md, docs/architecture/value-lifetime.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
## What changed

A `foreach` over a cursor filled one row object before the iteration started, stored *that object* in the loop variable's slot once, and then refilled the same object in place on each turn. So a write to the loop variable in the body replaced what the slot held, the filling and the reading came apart, and every later turn read what was written instead of the row it was on - no error, nothing left behind, just the wrong row processed. A `foreach` over a list never behaved that way, and [the developers' guide](../../docs/developers-guide/d4-imperative-statements.md), under *Foreach Statement*, already specifies the fixed behaviour: its expansion assigns the loop variable **inside** the loop in both arms (confirmed at line 408 for the cursor arm). This was the implementation diverging from its own written specification in one branch.

The change is one statement at each of the three hand-kept copies of the lending code - `program.Stack.Poke(stackIndex, row)` moved *inside* the iteration, at the top of each turn, just before `CursorSelect`:

| Site | Form | Reachable |
| --- | --- | --- |
| `ForEachNode.InternalExecute`, `ImperativeNodes.cs:442` | the `foreach … do <statement>` statement | yes |
| `ListForEachNode.Iterate`, `ListNodes.cs:1116` | the `foreach … do <expression>` expression, building a list | yes |
| `TableForEachNode.InternalExecute`, `ListNodes.cs:1462` | the same expression returning a table | no - the compiler never builds one |

The `Poke` that stood before the `while` was left where it was, as the ticket recommended: it is what the `finally`'s `Poke(stackIndex, null)` is balanced against, and dropping it would change the empty-source case. The third site has the same change and no test; nothing can reach it, which the standing accepted-tradeoff `NOTE:` above that class records.

A plain `Poke`, not `PokeOwned`: the loop lends the slot its row and goes on reading into it, so releasing what the slot holds would leave the cursor selecting into a disposed row. The leak that an assignment to a loop variable causes is unchanged and still accepted - see below.

## What to test, and the figures

Measured live through the built CLI, not through a fixture, on this working tree with the change applied and then with the three statements commented out and the solution rebuilt. Driven as:

```
artifacts/layout/debug/bin/dataphor.exe d4 run <script> --in-process --instance <name> \
  --library-directory <a copy of artifacts/layout/debug/Libraries> --instance-directory <a temp folder>
```

with `DATAPHOR_INSTANCE_DIRECTORY` set to the same folder, `raise Error(…)` used to get values back out, and a fresh instance folder for each of the two passes.

| What | Before | After |
| --- | --- | --- |
| statement form, 2-row cursor, write on turn 1, IDs each turn read | `99` | `92` |
| statement form, 3-row cursor, script-declared variable with explicit `cursor(…)` | `999` | `923` |
| statement form, 3-row cursor, script-declared variable over a plain table expression | `999` | `923` |
| statement form, 3-row cursor, `foreach var LRow in …` (the loop pushes the slot) | `999` | `923` |
| the same loop over a 3-element list | `923` | `923` |
| expression form over a 3-row cursor, through an operator's `var` write-back | `199` | `123` |
| the same expression over a 3-element list | `123` | `123` |
| empty cursor: turns run, and whether a script-declared variable reads nil afterwards | 0 turns, nil | 0 turns, nil |
| streams left behind, 3 rows, one assignment per turn into a row with one `Binary` column - cursor / list | 3 / 3 | 3 / 3 |

Those first four shapes write on turn 1 and *then* read, which is why the first digit is `9` in the two-digit and three-digit statement rows; the `92` / `923` is the ticket's own measured expectation. The expression row reads before it writes, so it starts at `1`.

The empty-cursor row did not need measuring to be safe - the new store is *inside* the `while`, which never runs for an empty cursor - but it was measured both ways anyway and is unchanged.

The stream count is deliberately unchanged: the change moves *when* a displaced value is orphaned (from the next store in the body to the top of the next turn) without changing *how many* are. That matters because the operand fixture's `AVarOperandGivenTheCallersLoopVariableLeavesTheLoopsValueAlone` asserts the call shape and the direct-assignment shape leak **equally** rather than asserting a count; both are plain stores into the same slot, so that case still holds and passed.

## The test added

One case, `EveryTurnOfAForEachReadsItsOwnRow`, in `tests/DAE.Server.Tests/AssignmentValueOwnershipSlotTest.cs`, next to `AssigningToTheVariableOfAForEachOverACursorLeavesTheLoopIntact`.

| Shape | Verifies |
| --- | --- |
| statement form over a cursor (`ForEachNode`) | the loop reads `1`, `2`, `3` after a write to the loop variable on turn 1; read `1`, `9`, `9` before the change |
| the same statement over a list | the comparison - unchanged by the fix, reads `1`, `2`, `3` both ways |
| expression form over a cursor (`ListForEachNode`), through an operator's `var` write-back | the second reachable copy of the loop; read `1`, `9`, `9` before the change |

All three shapes in one `Assert.Multiple`, each asserting the sequence of IDs the loop actually read rather than a turn count - which is what no case here asserted before: the cases around it count their turns with a variable of their own and so passed over a loop walking one stale row three times. Each shape is a D4 operator returning that sequence as a string, read with `Process.Evaluate` through a new private helper `TurnsSeenBy`.

**The case was confirmed to have teeth.** With the three statements commented out and the solution rebuilt, it fails with the two cursor shapes reading `199` and the list shape passing - exactly the specified split. Restored and rebuilt, it passes.

No test for `TableForEachNode`: nothing can reach it.

## Prose corrected in the same commit

- **`ImperativeNodes.cs`, the `NOTE:` on `AssignmentNode`'s borrowed branch (~line 1655).** It claimed the two loops differ after an assignment and cited this ticket. Reworded to the one thing now true of both: the top of the next turn stores the loop's value in the slot again - the next element over a list, the loop's own row over a cursor - and that is where the displaced value is orphaned. The citation is gone; the accepted tradeoff is kept intact, including that collecting the leak would mean the loop releasing what its slot holds whenever that is not the value it lent, a design deliberately not taken. The second paragraph's "the same two outcomes by loop" became "the same outcome".
- **`docs/migration-notes/extensions-engine/value-ownership.md` line 16**, the `done` entry about passing a loop variable to a `var` parameter. Its closing passage said the cursor loop keeps the operator's value for the rest of the loop and cited this ticket as a separate defect. Corrected to say both loops now behave the same way and to point at the new `d4-values.md` entry. Its `pages.tsv` key changed with the wording and was updated (`230115a18568` to `b9bfd174789b`); the page assignment is unchanged.
- **`docs/migration-notes/d4-values.md`**, the new entry, `Look for` of `foreach`. Says that a `foreach` over a cursor or a table whose body assigns to the loop variable - directly or through an operator's `var` parameter - now reads the row each turn is on, that such a script used to process one row repeatedly and report nothing, and that a script written around the old behaviour must keep its own variable while one that was silently skipping rows starts covering them. A new `pages.tsv` line was added for it. `python tools/docs-migration-notes/check_notes.py` gives **253 entries on 19 pages, 0 errors**.
- **`docs/architecture/value-lifetime.md`**, one clause on the loan paragraph: the loan is renewed at the top of every turn, which is what makes the loop variable hold the row or element that turn is on however the body wrote to it. The page is now **1,424 of its 1,500 words**; `python tools/docs-size-check/check_size.py` gives 43 files, 0 over the limit. `d4-values.md` is 1,797 of 4,000.
- The slot fixture's class summary now names the new case (the fixture's own `NOTE:` requires a case added to it to be read against that summary, not just appended), and `AssigningToTheVariableOfAForEachOverACursorLeavesTheLoopIntact`'s `<remarks>` was tightened: it had claimed its assertions were that the loop "sees every row", which that case does not pin - it counts turns with a separate variable. It now says it asserts the loop runs to its end and counts every row, and points at the new case for what each turn reads.

`docs/developers-guide/d4-imperative-statements.md` needed no change: it already specifies the fixed behaviour.

## Tests run

Built first (`dotnet build Dataphor.slnx`, 0 errors), then the implement-stage targeted set:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AssignmentValueOwnership|FullyQualifiedName~ContainerValueOwnershipTest|FullyQualifiedName~OperandOwnershipShapeTest|FullyQualifiedName~BufferedOperatorColumnOwnershipTest|FullyQualifiedName~CursorTest|Name=LanguageConstructs|Name=Operators|Name=OperatorText|Name=DeferredConstraintChecking"
```

**51 passed, 0 failed, 40 s.** That is the 50 the ticket measured plus the one case added. The three split fixtures are still matched by the `FullyQualifiedName~AssignmentValueOwnership` prefix (`…SlotTest`, `…OperandTest`, `…ScopeTest`), so the filter needed no widening.

No pre-existing failures surfaced, and `tickets/.pre-existing-error.md` was not written.

## For the reviewer

- **The widening to run.** The diff touches the imperative and list plan nodes, so the engine areas a regression would show up in are the ones that drive statements and cursors. The targeted set above plus the neighbouring `DAE.Server.Tests` fixtures and the coverage scripts for the imperative, cursor and list areas is the one ring wider. This is not a lexer, parser or compiler change and not a build-infrastructure change, so the part commands should not be needed.
- **Where the judgement is.** Two places. First, the `Poke` before the `while` was kept rather than dropped - it is now redundant for putting the row in the slot, and the argument for keeping it is that it balances the `finally`'s null and makes the zero-row case behave. Dropping it is the cleaner object graph and the larger behavioural risk; it was not measured in the dropped form here, only in the kept form. Second, the per-turn store was placed *before* `CursorSelect` rather than after, which makes the invariant true for the whole turn; the two orders are equivalent in every measurable way, because the slot and the select name the same row object.
- **What is deliberately not fixed.** The leak. An assignment to a loop variable still orphans what it displaces - 3 streams for the 3-row case measured above, the same before and after and the same for the list form. Collecting it would mean the loop releasing what its slot holds whenever that is not the value it lent (`Stack.IsSameValue` is public and would be the test), and the `NOTE:` on `AssignmentNode`'s borrowed branch records that as an accepted tradeoff. It was not reopened.
- **Known gap.** `TableForEachNode` carries the same change and nothing exercises it, because `Compiler.CompileForEachExpression` always builds a `ListForEachNode`. That is the third of three hand-kept copies, and keeping them in step by hand is exactly what the `NOTE:` at that class warns is the hazard - a reviewer checking that the three now agree is worth the minute it takes.
- **Not measured here.** Whether any shipped D4 under `libraries/` relies on the old behaviour. The fix stage measured seven `foreach` statements there and the `foreach` uses under `tests/libraries`, none writing to its loop variable, and `foreach row in …` cannot write to one (rejected at compile time with *"Target of an assignment must be a variable."*). That was taken on trust rather than re-measured.
