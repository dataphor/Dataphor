description: Running a statement should not change the statement, so that running the same one again does the same thing. A check that watches for this has been added and the whole test suite now runs with it on; it found one more place where the engine rewrites the statement it was handed, which turned out to be deliberate and is now recorded as such.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Server/StatementChangeCheck.cs, src/engine/DAE/Server/ServerProcess.cs, src/engine/DAE/Server/ServerPlan.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/AdornNode.cs, tests/DAE.Server.Tests/StatementChangeCheckSetUp.cs, tests/DAE.Server.Tests/StatementChangeCheckTest.cs
difficulty: hard
----
## What landed

A new `public static class StatementChangeCheck` in `src/engine/DAE/Server/StatementChangeCheck.cs`, off in every configuration, that the test assembly turns on for the whole run. Before a statement plan is compiled it takes a snapshot of what the statement says; after the compilation, and again after each execution, it takes another and compares. A difference is **recorded**, never thrown, and the test assembly fails the run from the recorded list.

A snapshot is the statement printed with `D4TextEmitter`, parsed back (the only deep copy of a D4 syntax tree there is), scrubbed of the writes the engine makes on purpose, and printed again. Both sides go through the identical pipeline, so an unfaithful round trip is unfaithful identically on both sides and the check does not fire on it.

Two places call it, both in the engine's own server:

- `ServerProcess.CompileStatement` - snapshot before `Compile(...)`, compare after, keep the snapshot on the plan.
- `ServerStatementPlan.Execute` - compare after `_program.Execute(...)`. This is what catches an edit made while the statement *runs*, and it also covers an execution that recompiled first, so `RecompileStatementPlan` needed no call of its own.

In `tests/DAE.Server.Tests/`: an assembly-wide `[SetUpFixture]` outside any namespace, which turns the check on and fails the run in its teardown, and `StatementChangeCheckTest`, eight cases over the check itself.

## Two places the implementation departs from the plan ticket, and why

**The snapshot is a small object, not a string.** The ticket's shape was `internal static string Snapshot(...)`. It is `internal static StatementSnapshot Snapshot(...)` instead, where `StatementSnapshot` carries two texts: the statement as printed, and the statement printed from the scrubbed copy. The comparison uses the scrubbed text; the failure report prints the unscrubbed one, so a reader is shown the statement the caller actually wrote rather than a rendering with placeholders in it. Without that, every failure inside a table indexer would read as `ScrubbedByTheStatementChangeCheck[...]` and tell the reader nothing.

**One of the ticket's unit cases is not achievable and was replaced.** The ticket asked for "a `by` clause filled in where there was none does not fire, a `by` clause **changed** from one the author wrote does". With a symmetric scrub - which is what "clear the clause from the copy" is - both sides lose the clause, so a clause that was *added* and a clause that was *changed* are indistinguishable and neither fires. Getting that case would need either a parsed-copy comparison with a tree comparator in the engine, or a snapshot that carries each indexer's clause separately so the two sides can be aligned; the remarks on `StatementChangeCheck.Scrub` record that, and name it as the answer if a write into a table indexer ever has to be caught. In its place the exemption's narrowness is pinned by `AChangeAroundATableIndexerFires`: the statement around the indexer, and the indexer's arity, are still compared.

## What the measurement run found

**All six part commands from the root `AGENTS.md`, run with the check on: 0 statements changed, 0 skipped as not round-trippable.** Getting there took two distinct causes, **both deliberate, so both became scrubs and neither became a ticket**:

- **A table indexer the compiler resolves in place** (`Compiler.CompileIndexerExpression`). The ticket named one of its three writes, the resolved `by` clause. It also replaces the indexer's *target* with the resolved table (`TableIndexerPairKey` became `.General.TableIndexerPairKey`) and each *term* with a re-emission of the node it compiled to. Found by the first probe run against `Coverage.Scripts:TableIndexer`, which recorded a difference for every statement in that script that indexes a table, at both stages. The scrub therefore covers the target and the terms as well as the clause, which makes it wide - see the tripwire below.
- **A reference target an `adorn` clause resolves in place** (`AdornNode.DetermineDataType`, `src/engine/DAE/Runtime.Instructions/AdornNode.cs:412`). `references AdornTarget { ID }` became `references .General.AdornTarget { ID }`. Found by the `C(?!a)` fixture part, in `CreateStatementTagRerunTest.TestPreparedAdornCreatingAndAlteringAReferenceExecutesAgain` - 3 recorded differences, all from that one case. The write already carried a comment at its own site saying why it is there ("so that subsequent compiles do not depend on current library context ... in remote contexts ... it is imperative"), so it is deliberate on the record, not a guess made here.

Both rewrites also **settle after one compilation** - compiling the already-resolved form resolves the same objects and re-emits the same text - so neither makes a second execution mean anything different, which is the rule the check is guarding. Each site gained a `NOTE:` saying the write is on purpose, that the stored script carries the resolved form, and that the check exempts it, so a later reader does not "fix" it.

No `bug-`/`debt-` tickets were filed and no temporary exemption entries were needed, because nothing the run found was a defect.

## What it costs

Best of two runs each, on this machine, Debug, final build:

| Part | Check off | Check on | Difference |
|---|---|---|---|
| `Ca` fixtures (134 cases) | 2 m 09 s | 2 m 17 s | +8 s, +6.2% |
| Second coverage part (52 cases) | 3 m 16 s | 3 m 16 s | none measurable |

Under the ticket's "about a tenth" threshold, so **no narrowing lever was pulled**: the check stays on for the whole assembly, and neither the loading-context skip nor the create-and-alter-only restriction was needed. Read these with the variance warning in the root `AGENTS.md` - the 6.2% is 8 seconds, which is inside what the same part has been seen to vary by on its own.

## What to test, and how

**Build:** `dotnet build Dataphor.slnx`.

**The check's own cases** (fast, no server):

```
dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~StatementChangeCheckTest"
```

Eight cases, each driving the check's comparison directly through reflection (the comparison is internal; the repository has no `InternalsVisibleTo` convention, and `MSSQLBinaryParameterTest` is the precedent cited). What each verifies:

| Case | What it pins |
|---|---|
| `AStatementNothingTouchedDoesNotFire` | the pipeline is stable: snapshotting a statement twice gives the same answer |
| `AStatementEditedInPlaceFires` | a live edit to the statement - the thing every defect in this class does - is seen |
| `TheObjectIDTagRemovedDoesNotFire` | the `DAE.ObjectID` exemption |
| `ADifferentTagRemovedFires` | that exemption is for that one tag and no other |
| `AResolvedTableIndexerDoesNotFire` | the table-indexer exemption, both the resolved `by` clause and the resolved target |
| `AChangeAroundATableIndexerFires` | that exemption reaches no further: the column read off the indexed row, and the number of terms, are still compared |
| `AResolvedReferenceTargetDoesNotFire` | the adorn reference-target exemption |
| `AChangeBesideAResolvedReferenceTargetFires` | that exemption is for the target name alone; the reference's columns are still compared |

**The neighbours of the three touched engine files** (about 20 s):

```
dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~StatementChangeCheckTest|FullyQualifiedName~CreateStatementTagRerunTest|FullyQualifiedName~HeldPlanStalenessTest|FullyQualifiedName~PreparedPlanRecompileTest|FullyQualifiedName~ViewTagPrecedenceTest|FullyQualifiedName~DeviceClassAttributeRerunTest"
```

30 cases; these are the fixtures that own the previous seven instances of this defect class and the recompile-before-execute path the check hangs off.

**The wide run.** Because the check now runs for every statement of every script, this change really does go through everything, so the right review run is the six part commands under "Agents run the suite in parts" in the root `AGENTS.md`, each once. All six were run green on this change (the implement log of each is in `tickets/.logs/debt-compiling-a-statement-must-not-change-the-statement.*.log`), so a reviewer who has made no further edit can reasonably run the two most likely to move - the `C(?!a)` fixtures, which is where the adorn case lives, and the second coverage part - rather than all six; CI runs everything in both configurations on the push either way.

**Usage, for a human who wants to see it work.** Nothing in the product turns the check on; it is a public static switch. To watch it fire, add a write into a statement somewhere in the compiler and run any part command: the run's exit code goes to 1, the "TearDown failed for test fixture StatementChangeCheckSetUp" line says what happened, and each recorded difference prints the stage ("compiling" or "executing"), the statement's locator and position, and both texts.

## Known gaps, and things a reviewer should push on

- **The table-indexer exemption is wide.** The check is blind to any change inside a table indexer's target or its terms, because the compiler replaces them wholesale and nothing distinguishes its rewrite from another one. This is stated in `Scrub`'s remarks with the way out. Judge whether that is the right trade; the alternative costs a reflective tree comparator in production code.
- **The failing run's summary line lies.** `dotnet test` still prints `Passed! - Failed: 0` when the only failure is this fixture's teardown. The exit code is 1 (measured by a deliberate probe), which is what CI and the ticket runner read, so a red run is red - but the terse summary is not where you see it. Recorded in the `[SetUpFixture]`'s remarks.
- **The skip counter has never been non-zero.** Every part reported 0 skips, so the "an emitter gap must not fail the suite" path is exercised by nothing. It is reported as an NUnit warning when it is non-zero rather than printed on every run, so a rise will surface without adding noise - but the path itself is untested.
- **`StatementChangeCheck` is a new public type on the engine assembly.** It had to be public for the test assembly to reach the switch. Confirm that is acceptable, or say what the alternative should be.
- **The unit cases reach the comparison by reflection**, so renaming `Take` or `StatementSnapshot.ComparedText` breaks them at run time rather than at compile time. Each reflective lookup asserts it found something, with a message saying the case is otherwise proving nothing.
- **Nothing was done for an expression plan, a server in another process, or a loading context** - all three deliberate, each said so in the class's remarks.

## No migration note, and no architecture text

**No migration note.** The check is off in every configuration, adds no error code, changes no D4 semantics, no class name, no file format and no contract shape, and changes nothing an application or a deployment script contains. The two `NOTE:` comments document behaviour that already existed; neither write is new. The one thing a custom C# extension could notice is the new public type, which is additive and which nothing existing names.

**No architecture text.** `docs/architecture/sessions-processes-plans.md` would own the subject and is at its 1,500-word cap (1,491 words, measured 2026-12-13 and unchanged). The rule, its three exemptions and the blind spot live in the class's own remarks and in the `NOTE:` at each compiler site.
