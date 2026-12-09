description: A `case` statement whose branch is a single variable declaration, with no begin/end around it, quietly corrupts the rest of the routine it is in. Loops were just fixed for exactly this reason; `case` is the statement that was missed.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4, docs/migration-notes/d4-values.md, docs/architecture/value-lifetime.md
repro: verified
----
## The rule, and where it is not held

A variable declaration takes a slot on the process's stack and relies on the scope around it to give that slot back. Every statement that takes a *sub-statement* as a body therefore has to compile that body as its own scope, whether or not the script wrote `begin ... end` around it - otherwise the compiler counts the declaration into the enclosing scope while the run does something else with it, and from that point on every variable in the routine is read at the wrong offset.

The compiler says "this is a scope" by compiling the body through `Compiler.CompileFrameNode` rather than `Compiler.CompileStatement`. `if` does. All four looping statements now do - `foreach` was the last, fixed in `ticket(implement): bug-a-loop-body-that-declares-a-variable-unbalances-the-stack`, which is where this was found. The `try` arms do, and an error handler's body is a scope at run time (`ErrorHandlerNode` pushes its own frame and releases above it).

`case` does not. Its branch bodies - and its `else` body - are compiled with `CompileStatement`, and `CaseItemNode` does nothing at run time, so nothing frames them.

`case` is worse off than `foreach` was, in that it is wrong for a *single* run of the statement rather than only from the second turn of a loop: the compiler counts a declaration in **every** branch, while the run executes at most one of them. So the miscount is the number of branches that declare, minus one if the branch that ran declared something - which means even a one-branch `case` is wrong whenever that branch is not taken.

## How it was measured

Four scripts, each run through `artifacts/layout/debug/bin/dataphor.exe d4 run --in-process` against a copy of the shipped libraries, on the engine built from `ticket(implement): bug-a-loop-body-that-declares-a-variable-unbalances-the-stack`. Each declares a guard variable, runs a `case` whose branch is a bare declaration, and reads the guard back:

| Script shape | What came back |
| --- | --- |
| `case when false then var LA ...; when true then var LB ...; end;` | `Stack index out of range (2).` |
| `case when false then var LA ...; end;` (branch not taken) | `Stack index out of range (1).` |
| `case 1 when 1 then var LA ...; when 2 then var LB ...; end;` (the selected form) | `Stack index out of range (2).` |
| `case when false then var LA ...; else var LB ...; end;` | `Stack index out of range (2).` |

The same shape written with `if` - `if false then var LA ... else var LB ...;` - reads the guard back correctly, which is the contrast that says the defect is the missing scope and not the declaration.

**"Stack index out of range" is the Debug build talking.** The bounds check that raises it is inside `#if DEBUG` in `Stack.Peek`/`Poke`/the indexer (`src/engine/DAE/Stack.cs`). A Release build has no check, so the same script reads whatever slot the arithmetic lands on - a wrong value, or a .NET cast failure naming an engine type when the slot holds something of another shape. The Release behaviour was not measured; a fix should confirm which of the two it is, because it decides how the migration note describes what an application would have seen.

## What is wanted

The scope, at the four live sites in `Compiler.CompileCaseStatement` - the branch body and the `else` body of the selected form (`case <expression> when ...`) and of the unselected form (`case when ...`). `Compiler.CompileCaseItemStatement` holds the same two sites and is unreachable today (its only caller is the commented-out line at the top of `CompileCaseStatement`); keep it in step rather than leaving one copy of the rule and one of the defect.

This changes D4 semantics - a script that used to fail now runs - so it needs a migration-note entry under `docs/migration-notes/` the way the `foreach` fix got one, and the `Look for` term is `case`.

## The class, not just this instance

This is the second instance of one class: *a statement body that the compiler counts as a declaration site but the run does not enter, or enters more than once*. The instance is worth fixing; the class is worth closing, and the cheap way to close it is one test rather than an assertion the compiler would have to carry.

`tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4` already holds the loop half of that test, appended by the `foreach` fix: one block with a bare variable declaration as the body of each of the seven looping shapes, each followed by a read of a guard variable declared before the loop. Extend it to the statements this ticket is about and to the ones that are correct today, so that the next statement form added without a scope around its body fails here:

- `case`, both forms, with the declaring branch taken and not taken, and with a declaring `else`
- `if`, both branches
- a `try ... except` handler body, and both arms of `try ... finally`

Each arm must declare a distinctly named variable. With one shared name, the first leaked slot turns the next arm's declaration into a duplicate-identifier *compile* error, which fails the test for the wrong reason and hides the behaviour under test.

## What not to change

The run-time side. `CaseItemNode` holding no execution of its own is how `CaseNode` and `SelectedCaseNode` drive their children, and both already release correctly for a branch body that is a block. The fix is on the compiling side, and it is the same one-call substitution the `foreach` fix was.
