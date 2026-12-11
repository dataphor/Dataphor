description: A `case` statement whose branch was a single variable declaration, with no begin/end around it, quietly corrupted the rest of the routine it was in. Each branch and each `else` now gets its own scope, the way `if` and the loops already did, and one test pins the rule for every branching and error-handling shape.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4, docs/migration-notes/d4-values.md, tools/docs-migration-notes/pages.tsv, docs/architecture/value-lifetime.md
difficulty: easy
----
## What the defect was

A variable declaration takes a slot on the process's stack and relies on the scope around it to give that slot back. Every statement that takes a *sub-statement* as a body therefore has to compile that body as its own scope - by compiling it through `Compiler.CompileFrameNode` rather than `Compiler.CompileStatement` - whether or not the script wrote `begin ... end` around it. `if` and all four looping statements did; `case` did not, in either of its forms, for either a branch body or the `else` body.

`case` is wrong on a *single* run rather than only from the second turn of a loop, because the compiler counts a declaration in every branch while the run executes at most one. So a one-branch `case` is wrong whenever that branch is not taken.

## What changed

Six call sites, all inside the two `case`-compiling functions in `src/engine/DAE/Compiling/Compiler.cs`, each `CompileStatement` becoming `CompileFrameNode`:

- `CompileCaseStatement`, selected form (`case <expression> when ...`): the branch body (now `Compiler.cs:1219`) and the `else` body (`:1233`). A five-line comment sits at the first site in the house style the `foreach` fix used.
- `CompileCaseStatement`, unselected form (`case when ...`): the branch body (`:1251`) and the `else` body (`:1260`).
- `CompileCaseItemStatement` (`:1156` and `:1164`) - unreachable today, its only caller being its own recursion reached from the commented-out line at the top of `CompileCaseStatement`. Kept in step so the file does not hold one copy of the rule and one of the defect. Its two `CompileStatement(plan, new DelimitedBlock())` calls beside them were deliberately left alone: an empty block declares nothing.

No run-time change. `CaseItemNode` still has no execution of its own; `CaseNode` and `SelectedCaseNode` drive their children as before.

## The test added

One block appended to `tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4`, below the loop block the `foreach` fix left there, headed by a comment naming this ticket. It declares a guard variable and then runs a bare variable declaration as the body of twelve branching and error-handling shapes, reading the guard back after each:

| Arm | What it verifies |
| --- | --- |
| `case when` with the first branch taken | a taken branch body is a scope |
| `case when` with the second branch taken | an untaken branch body does not leak its slot |
| one-branch `case` with no branch taken | the single-branch case, which was wrong even so |
| `case when ... else` reaching the `else` | the unselected form's `else` body is a scope |
| `case <expr> when` with a branch taken | the selected form's branch body |
| `case <expr> when ... else` reaching the `else` | the selected form's `else` body |
| `if ... else`, taken arm and `else` arm | regression guard - already correct before this change |
| `try ... except` with no error raised | regression guard - the protected statement |
| `try ... except` reaching a bare handler | regression guard - the handler body's frame |
| `try ... except on E : Error do` | regression guard - the parameterized handler body |
| `try ... finally` | regression guard - both arms |

The six `if`/`try` arms were run on their own against the *unpatched* engine during the fix stage and pass there, so they are guards for behaviour that was already right rather than new failures. The point of including them is to close the class - *a statement body the compiler counts as a declaration site but the run does not enter, or enters more than once* - so that the next statement form added without a scope around its body fails here.

**Every arm declares a distinctly named variable on purpose**, and the block's comment says so: with one shared name the first leaked slot would turn the next arm's declaration into a duplicate-identifier *compile* error, failing the test for the wrong reason and hiding the behaviour under test. Don't collapse the names.

No stream arm, unlike the loop block above it: a `case` leaks at most one slot per execution and the enclosing frame releases it with `ReleaseAbove` when it unwinds, so a `Binary` declared in a branch does not accumulate. That was read off `FrameNode.InternalExecute` and `Stack.ReleaseAbove` rather than measured.

## Documentation

- `docs/migration-notes/d4-values.md` - new entry, `Look for` term `` `case` ``, beside the `foreach` entry a reader finds by the same search. Its `pages.tsv` key is `c4b049e76fe2`. The page the taxonomy would otherwise suggest, `d4-language.md`, measures 3,961 words of its 4,000-word cap, so an entry there would force a page split that is not this ticket's work; `d4-values.md` was at 2,737 and the size check passes with the entry in.
- `tools/docs-migration-notes/pages.tsv` - the entry's line.
- `docs/architecture/value-lifetime.md` - two words: the scope list now reads "the body of a loop, each branch of an `if` or a `case`, a `try ... except` handler". **That page is at 1,495 of its 1,500-word cap** - five words of headroom. Anything longer there needs a page split, which is out of scope here.

## Validation run

Build and targeted tests, per the project's rules for the implement stage - no part commands, no full suite.

- `dotnet build Dataphor.slnx` - 0 errors, 203 warnings (all pre-existing; none in the changed file). This also re-assembles the coverage script into `artifacts/layout/debug`, which is where the test reads it from - verified by grepping the layout copy for the new block's last variable name.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=LanguageConstructs|Name=Conditionals|Name=ParserEmitter|Name=NodeOptimization|Name=PlanCache"` - **7 passed, 0 failed, 22 s**. The script this ticket changes, the `case`-expression coverage beside it, and the three consumers of plan shape and emitted D4 that a new `FrameNode` in the tree could disturb.
- `python tools/docs-migration-notes/check_notes.py` - 306 entries on 26 pages, 0 errors.
- `python tools/docs-size-check/check_size.py` - 52 files, 0 over the limit.

No pre-existing failures surfaced.

## For the reviewer

Honest about what is and is not nailed down:

- **The Release symptom and the silently-wrong-value shape were measured in the fix stage of *this* ticket**, not carried over from the `foreach` fix - which is the correction that matters, because the `foreach` ticket had assumed the Debug `Stack.Peek`/`Poke` bounds check was a net. It is not: that check is inside `#if DEBUG` and only fires when the shifted offset reads *below* the frame's base. With enough variables declared before the `case`, Debug and Release behave identically and the script silently answers with a neighbour's value. Measured there with four Integers before a two-branch `case`: `C=2 D=3` where `C=3 D=4` is correct, in both configurations.
- **The fix itself was confirmed in the fix stage**, in a detached worktree at the parent commit, by re-running every shape against a patched `DAE.dll`. This stage re-confirms it only through the appended test block, which passes. Nobody has re-run the hand scripts against the committed tree; if you want that, `dataphor d4 run --in-process` over a copy of the shipped libraries is the harness.
- **Three plan-shape claims were checked by reading, not by a test**, and are worth a second pair of eyes if you doubt any: `FrameNode.EmitStatement` returns `Nodes[0].EmitStatement(mode)`, so emitted D4 is unchanged (`CaseNode`/`SelectedCaseNode` read `Nodes[1]`/`Nodes[0]` and get the frame, which delegates); `SelectedCaseNode.InternalBindingTraversal` pushes its nameless selector symbol *outside* the new frames, so the nameless `StackReferenceNode`s in `Nodes[1]` are unaffected; and the `ParserEmitter`/`NodeOptimization`/`PlanCache` fixtures in the run above are the mechanical check on those.
- The case *expression* path (`CompileCaseExpression`) is untouched - an expression cannot declare a variable, so it owes no frame.
- Review's wider ring, if you want one: the other fixtures in `tests/DAE.Server.Tests` around language constructs and plan shape, plus any coverage script that leans on emitted D4.
