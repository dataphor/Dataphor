description: A loop over the rows of a query or the items of a list, whose body is a single variable declaration with no begin/end around it, used to quietly corrupt the rest of the routine; it now gets its own scope the way the three other kinds of loop already do, with a test that pins the rule for every looping statement.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Runtime.Instructions/ListNodes.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4, docs/migration-notes/d4-values.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
## What changed

**The fix, one line.** `CompileForEachStatement` in `src/engine/DAE/Compiling/Compiler.cs` (around line 1493) now adds the loop body with `CompileFrameNode` instead of `CompileStatement`, with a three-line comment above it saying the rule - a loop body is a scope - and that `while`, `for` and `do ... while` already compile their bodies this way. Nothing else about the method changed.

**The three hand-written notes.** The `// TODO: Stack imbalance if the iteration statement allocates a variable` note at `src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs:451` is gone, settled by the fix. The two at `src/engine/DAE/Runtime.Instructions/ListNodes.cs:1144` and `:1475` are replaced, each by one line saying the body of the expression form is an expression and so cannot leave a slot behind - the condition those notes describe cannot arise there.

**The test**, appended to `tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4` (already a coverage script at `tests/DAE.Server.Tests/coverage-manifest.json:51`, so no manifest change). It pins the rule for every looping statement rather than only the shape that was broken:

- one `begin ... end` block holding seven loops - `foreach var` over a cursor, `foreach row`, `foreach` over an externally declared row variable, `foreach` over a list, `while`, `for`, `do ... while` - each with a single `var` declaration for its whole body, each followed by a check that a variable declared before the loop still reads `99`. The `while` and `do ... while` arms advance their condition in one statement through a helper operator `LoopScopeBump(var ANum : Integer) : Integer`, which increments and returns its `var` parameter.
- an operator `LoopScopeResult()` whose body is such a loop followed by `result := 42`, called and compared with `42` - the shape that used to return nothing.
- a five-turn loop whose body declares a `Binary`, with `Diagnostics.StreamCount()` read either side of the enclosing block and compared - the leak.

Each loop body declares a distinctly named variable (`LY1` … `LY7`) on purpose. With one shared name, the first leaked slot made the *second* loop's declaration a duplicate-identifier compile error, which fails the test but masks the behaviour under test; with distinct names, the failure at HEAD is the symptom the ticket measured.

**The migration note**, a row appended to `docs/migration-notes/d4-values.md` (not `d4-language.md`, which is 3,963 words against the 4,000-word cap), with its page assignment added to `tools/docs-migration-notes/pages.tsv`. Both checks pass: `python tools/docs-migration-notes/check_notes.py` reports `299 entries on 25 pages, 0 errors` and `python tools/docs-size-check/check_size.py` reports `0 over the limit`.

## Validation performed

`dotnet build Dataphor.slnx` - 0 errors, 203 warnings (all pre-existing `WFDEV`/`CS0618`-class warnings in the WinForms and test projects; none suppressed).

Targeted tests, both green:

- `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=LanguageConstructs|Name=Operators|Name=StreamValues|Name=BinaryComparison|Name=OperatorText|Name=DeferredConstraintChecking"` - 7 passed.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~AssignmentValueOwnershipSlotTest"` - 8 passed.

**The test was proved to reproduce the defect, not merely to pass.** With the one-line fix reverted and the solution rebuilt, `--filter "Name=LanguageConstructs"` fails at `LanguageConstructs@376:11` - the first guard check after the `foreach` over a cursor - with `Unable to cast object of type 'Alphora.Dataphor.DAE.Runtime.Data.Row' to type 'System.Int32'`, exactly the symptom the fix ticket measured. The fix was then reapplied and the full targeted set re-run green. A note for whoever repeats this: `dotnet build src/engine/DAE/DAE.csproj` alone is **not** enough to see a behaviour change in a coverage-script test - the coverage scripts and the engine are read from `artifacts/layout`, so a change only shows after `dotnet build Dataphor.slnx`. A first revert attempt built only the project and misleadingly reported green.

No full-suite or part runs were done; per the project's stage rule that is review's call and CI's job.

## What a reviewer should look at

- **The frame cannot hide the loop variable, and that is the one thing worth re-checking.** The fix ticket argued it four ways (name resolution walks the whole stack window; `PushFrame(int)` inherits the row-context flag so `foreach row` still resolves columns; the duplicate-name check scans the window, not the frame; `FrameNode.EmitStatement` returns its child so emitted D4 is unchanged). All four arguments were taken from the fix ticket rather than re-derived here; the test exercises all four `foreach` shapes and passes, which is the evidence actually gathered.
- **Test breadth versus the project's one-test-per-behaviour rule.** Seven loop arms plus two shapes in one block is deliberately broader than the defect - the point is that a looping statement added later without a scope around its body fails here. A reviewer who thinks that over-reaches can cut the `while`/`for`/`do ... while` arms, which were correct at HEAD and are there as a guard, not as a reproduction.
- **Nothing was done about the second-order effect the fix ticket recorded** (at HEAD a `foreach` inside a block left its row in the loop-variable slot, and the block's `ReleaseAbove` disposed a row the loop's `using` had already disposed). The fix removes the condition, so there is nothing to fix; it is mentioned here only so a reviewer meeting the double dispose in the history knows it was seen and judged moot.
- **No tripwires were parked** in code or docs by this ticket.

## Review findings

(for the reviewer to fill)
