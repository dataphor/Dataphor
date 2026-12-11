description: A `case` statement whose branch is a single variable declaration, with no begin/end around it, quietly corrupts the rest of the routine it is in. Give each branch and each `else` its own scope, the way `if` and the loops already do, and add one test that pins the rule for every branching and error-handling shape.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4, docs/migration-notes/d4-values.md, tools/docs-migration-notes/pages.tsv, docs/architecture/value-lifetime.md
difficulty: easy
repro: verified
----
## The rule, and where it is not held

A variable declaration takes a slot on the process's stack and relies on the scope around it to give that slot back. Every statement that takes a *sub-statement* as a body therefore has to compile that body as its own scope, whether or not the script wrote `begin ... end` around it - otherwise the compiler counts the declaration into the enclosing scope while the run does something else with it, and from that point on every variable in the routine is read at the wrong offset.

The compiler says "this is a scope" by compiling the body through `Compiler.CompileFrameNode` rather than `Compiler.CompileStatement`. `if` does (`Compiler.cs:1120` and `:1123`). All four looping statements now do - `foreach` was the last, fixed in `ticket(implement): bug-a-loop-body-that-declares-a-variable-unbalances-the-stack`, which is where this was found. Both arms of `try ... finally` do (`Compiler.cs:1596` and `:1597`) and so does the protected statement of `try ... except` (`:1607`); an error handler's body is compiled with `CompileStatement` but inside a `plan.Symbols.PushFrame()`/`PopFrame()` pair, and `ErrorHandlerNode` pushes its own run-time frame and releases above it, so the handler body is a scope at both ends.

`case` does not. Its branch bodies - and its `else` body - are compiled with `CompileStatement`, and `CaseItemNode.InternalExecute` returns null without doing anything, so nothing frames them.

`case` is worse off than `foreach` was, in that it is wrong for a *single* run of the statement rather than only from the second turn of a loop: the compiler counts a declaration in **every** branch, while the run executes at most one of them. So the miscount is the number of branches that declare, minus one if the branch that ran declared something - which means even a one-branch `case` is wrong whenever that branch is not taken.

## What was measured

Everything below was run with `dataphor d4 run --in-process` over a copy of the shipped libraries and a temporary instance directory. Each script declares a guard variable, runs a `case` whose branch is a bare declaration, and reads the guard back. Debug is the layout at `artifacts/layout/debug` built from this ticket's parent commit; Release is `artifacts/layout/release` as built on 9 December 2026, which predates the `foreach` fix - that fix changes only `CompileForEachStatement` and nothing in these scripts is a loop, so the comparison holds.

| Script shape | Debug | Release |
| --- | --- | --- |
| `case when false then var LA ...; when true then var LB ...; end;` | `Stack index out of range (2).` | `Index was outside the bounds of the array.` |
| `case when false then var LA ...; end;` (no branch taken) | `Stack index out of range (1).` | `Index was outside the bounds of the array.` |
| `case 1 when 1 then var LA ...; when 2 then var LB ...; end;` (the selected form) | `Stack index out of range (2).` | `Index was outside the bounds of the array.` |
| `case when false then var LA ...; else var LB ...; end;` | `Stack index out of range (2).` | `Index was outside the bounds of the array.` |

The same shape written with `if` - `if false then var LA ... else var LB ...;` - reads the guard back correctly in both configurations, which is the contrast that says the defect is the missing scope and not the declaration.

**The Debug bounds check is not a net, and that corrects what the fix ticket assumed.** The check that raises *Stack index out of range* is inside `#if DEBUG` in `Stack.Peek`/`Poke`/the indexer (`src/engine/DAE/Stack.cs`), and it only fires when the shifted offset reads *below the frame's base*. Where enough variables are declared before the `case` for the shifted read to land on another live slot, there is no check to fire and **Debug and Release behave identically** - the script silently answers with the wrong value, or fails with a .NET cast message naming CLR types. Measured, with four Integer variables declared before the two-branch `case` above:

| Script | Debug | Release |
| --- | --- | --- |
| four Integers `1,2,3,4` declared, then the `case`, then read the third and fourth | `C=2 D=3` (correct: `C=3 D=4`) | `C=2 D=3` |
| the fourth declared `String := 'four'` instead, then read it | `Unable to cast object of type 'System.Int32' to type 'System.String'.` | the same message |

So the shallow shapes in the first table are the *lucky* ones: they raise. The ordinary shape - a `case` part-way down a routine that has already declared a few variables - reads its neighbour's value and carries on, in a Debug build as much as in a Release one. That is what the migration note has to describe, and it is the worst of the three outcomes.

**The fix was confirmed before this ticket was written.** The four substitutions below were applied in a detached worktree at the parent commit, `src/engine/DAE/DAE.csproj` was built there (8 s), the one assembly it produced was copied over a copy of the debug `bin` folder, and every script above was re-run against it: all four `case` shapes read their guard back as `99`, the four-Integer script reads `C=3 D=4`, and the String script reads `four`. The worktree has been removed and the tree is clean; nothing of that experiment is in the repository.

**No separate stream-leak symptom.** Unlike the loop, a `case` leaks at most one slot per execution, and the enclosing frame - a `begin ... end` block, an operator body, the batch - releases it with `ReleaseAbove` when it unwinds, so a `Binary` or `Graphic` declared in a branch does not accumulate. This is read off `FrameNode.InternalExecute` and `Stack.ReleaseAbove` rather than measured, and it is why the test below has no stream arm where the loop test has one.

## The change

Four live sites, all in `Compiler.CompileCaseStatement`, each `CompileStatement` becoming `CompileFrameNode`:

- the branch body of the selected form (`case <expression> when ...`), `caseItemNode.Nodes.Add(CompileStatement(plan, caseItemStatement.ThenStatement));`
- the `else` body of the selected form, `caseItemNode.Nodes.Add(CompileStatement(plan, localStatement.ElseStatement));`
- the branch body of the unselected form (`case when ...`), the same first line again
- the `else` body of the unselected form, the same second line again

Each of those two lines appears exactly twice in the whole file, both times inside `CompileCaseStatement`, so the substitution can be made by exact text and checked by count. Carry a comment at the first site in the house style the `foreach` fix used, saying that a branch body is a scope and naming `if` and the loops as the statements that already compile theirs that way.

`Compiler.CompileCaseItemStatement` holds the same two sites and is unreachable today - its only caller is its own recursion, reached from the commented-out line at the top of `CompileCaseStatement`, and nothing else in the repository calls it. Keep it in step rather than leaving one copy of the rule and one of the defect: substitute the two calls that compile a real statement (`statement.CaseItems[index].ThenStatement` and `statement.ElseStatement`) and leave the two `CompileStatement(plan, new DelimitedBlock())` calls beside them alone - an empty block declares nothing, and framing it would only add noise to a function nothing runs.

Three things that were checked by reading, so they need no re-deriving:

- `FrameNode.EmitStatement` returns `Nodes[0].EmitStatement(mode)`, so the D4 the server prints and emits is unchanged. `CaseNode.EmitStatement` and `SelectedCaseNode.EmitStatement` read `node.Nodes[1]`/`node.Nodes[0]` and get the frame, which delegates.
- `SelectedCaseNode.InternalBindingTraversal` pushes a nameless symbol around nodes 2..n to mirror the selector slot the compiler pushed, and `FrameNode.InternalBindingTraversal` pushes a frame inside that, so the nameless `StackReferenceNode`s in `Nodes[1]` are unaffected - they are compiled and bound outside any branch body.
- The case *expression* is a different compiler path (`CompileCaseExpression`, `Compiler.cs:12928`) and is untouched. An expression cannot declare a variable, so it owes no frame.

## The test: close the class, not just this instance

This is the second instance of one class: *a statement body that the compiler counts as a declaration site but the run does not enter, or enters more than once*. The cheap way to close it is one test rather than an assertion the compiler would have to carry.

`tests/libraries/TestFramework.Coverage.Scripts/Documents/LanguageConstructs.d4` already holds the loop half, appended by the `foreach` fix: one block with a bare variable declaration as the body of each of the seven looping shapes, each followed by a read of a guard variable declared before the loop. Append the branching and error-handling half below it, so that the next statement form added without a scope around its body fails here.

The block below was run as written: it fails at its first guard read against the unpatched Debug engine (`Stack index out of range (2).`), and reaches its end against the patched one. Its `if` and `try` arms were also run on their own against the *unpatched* engine and pass there, so those arms are regression guards for behaviour that is already correct rather than new failures. The closing `raise` is the harness used to read the result out and is not part of the test - drop it, and let the block end after the last guard check.

```
begin
	var LGuard : Integer := 99;

	case
		when true then var LB1 : Integer := 1;
		when false then var LB2 : Integer := 2;
	end;
	if LGuard <> 99 then
		raise Error('a case whose taken branch declares a variable unbalanced the stack');

	case
		when false then var LB3 : Integer := 3;
		when true then var LB4 : Integer := 4;
	end;
	if LGuard <> 99 then
		raise Error('a case whose untaken branch declares a variable unbalanced the stack');

	case
		when false then var LB5 : Integer := 5;
	end;
	if LGuard <> 99 then
		raise Error('a case no branch of which is taken unbalanced the stack');

	case
		when false then var LB6 : Integer := 6;
		else var LB7 : Integer := 7;
	end;
	if LGuard <> 99 then
		raise Error('a case whose else declares a variable unbalanced the stack');

	case 1
		when 1 then var LB8 : Integer := 8;
		when 2 then var LB9 : Integer := 9;
	end;
	if LGuard <> 99 then
		raise Error('a selected case whose taken branch declares a variable unbalanced the stack');

	case 1
		when 2 then var LB10 : Integer := 10;
		when 3 then var LB11 : Integer := 11;
		else var LB12 : Integer := 12;
	end;
	if LGuard <> 99 then
		raise Error('a selected case whose else declares a variable unbalanced the stack');

	if true then var LB13 : Integer := 13 else var LB14 : Integer := 14;
	if LGuard <> 99 then
		raise Error('an if whose taken branch declares a variable unbalanced the stack');

	if false then var LB15 : Integer := 15 else var LB16 : Integer := 16;
	if LGuard <> 99 then
		raise Error('an if whose else declares a variable unbalanced the stack');

	try
		var LB17 : Integer := 17;
	except
		var LB18 : Integer := 18;
	end;
	if LGuard <> 99 then
		raise Error('a try whose protected statement declares a variable unbalanced the stack');

	try
		raise Error('reaching the handler');
	except
		var LB19 : Integer := 19;
	end;
	if LGuard <> 99 then
		raise Error('a try whose handler body declares a variable unbalanced the stack');

	try
		raise Error('reaching the parameterized handler');
	except
		on E : Error do
			var LB20 : Integer := 20;
	end;
	if LGuard <> 99 then
		raise Error('a try whose parameterized handler body declares a variable unbalanced the stack');

	try
		var LB21 : Integer := 21;
	finally
		var LB22 : Integer := 22;
	end;
	if LGuard <> 99 then
		raise Error('a try..finally whose arms declare variables unbalanced the stack');
end;
```

**Every arm declares a distinctly named variable, and that is load-bearing rather than a style choice.** With one shared name the first leaked slot turns the next arm's declaration into a duplicate-identifier *compile* error, which fails the test for the wrong reason and hides the behaviour under test. Head the block with a comment that says so and names this ticket, the way the loop block above it does.

The file is tabs and CRLF with no byte-order mark; keep all three. The coverage script runs from the layout rather than from `tests/libraries/`, so `dotnet build Dataphor.slnx` has to re-assemble it before `dotnet test --no-build` sees the new block.

## Documentation

**The migration note goes on `docs/migration-notes/d4-values.md`**, beside the `foreach` entry a reader will find by the same search. The page the declared taxonomy would otherwise suggest, `d4-language.md` ("D4 statements, expressions and operator signatures"), measures **3,961 words against its 4,000-word cap** (`python tools/docs-size-check/check_size.py`, 10 December 2026), so an entry there would force a page split that is not this ticket's work; `d4-values.md` measures 2,737. The sibling entry and the measurement agree, and the symptom is value lifetime - a slot that is never given back - so the choice is not only the cheap one.

The `Look for` term is `` `case` ``. The `Change` cell has to carry the three outcomes, in the order of how loud they are: a script that *silently reads the wrong value* (the ordinary shape, in Debug as much as in Release), a .NET cast message naming CLR types where the slot it lands on holds something of another shape, and *Stack index out of range* or *Index was outside the bounds of the array* where the shift reads below the frame's base. Say that every shape is affected - both forms of the statement, a branch taken and a branch not taken, and the `else` - and that a one-branch `case` is wrong whenever its branch is not taken. The `What to do` cell: nothing to do for a script that does not declare a variable directly in a branch; a script written around the old behaviour was reading a wrong value or failing, so re-check what a routine does after such a `case`; and putting `begin ... end` around the branch body - the usual workaround - behaves exactly as it did before. Add the entry's line to `tools/docs-migration-notes/pages.tsv` by running `python tools/docs-migration-notes/check_notes.py` and copying the key out of the `no ... line assigns it a page` finding.

**`docs/architecture/value-lifetime.md` needs two words.** Its list of the constructs that open a scope says "the body of a loop and each branch of an `if`" and does not name `case`. The edit measured is to read "the body of a loop, each branch of an `if` or a `case`, a `try ... except` handler", which takes the page from 1,493 to **1,495 of its 1,500-word cap** - measured by applying it and running `python tools/docs-size-check/check_size.py`, which passes. That leaves the page with five words of headroom, so write no more there than those two words; anything longer needs a split, which is not this ticket's work either.

## What not to change

The run-time side. `CaseItemNode` holding no execution of its own is how `CaseNode` and `SelectedCaseNode` drive their children, and both already release correctly for a branch body that is a block. The fix is on the compiling side, and it is the same one-call substitution the `foreach` fix was.

## Validation

Targeted, per the project's rules for this stage - no part commands and no full suite; CI runs those on the push.

- `dotnet build Dataphor.slnx` - which also re-assembles the coverage script into the layout.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "Name=LanguageConstructs|Name=Conditionals|Name=ParserEmitter|Name=NodeOptimization|Name=PlanCache"` - the script this ticket changes, the `case`-expression coverage beside it, and the three consumers of plan shape and emitted D4 that a new `FrameNode` in the tree could disturb.
- `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` after the documentation edits.

Name the filters used in the handoff so review can see what was covered and widen by one ring.

## TODO

- Replace the four `CompileStatement` calls in `Compiler.CompileCaseStatement` with `CompileFrameNode`, with a comment at the first site in the house style.
- Make the same two substitutions in the unreachable `Compiler.CompileCaseItemStatement`, leaving its two `new DelimitedBlock()` calls alone.
- `dotnet build Dataphor.slnx`.
- Append the test block above to `LanguageConstructs.d4`, headed by a comment naming this ticket and saying why each arm declares a distinctly named variable; drop the closing `raise`. Keep tabs, CRLF and no byte-order mark.
- Add the migration-note entry to `docs/migration-notes/d4-values.md` and its line to `tools/docs-migration-notes/pages.tsv`.
- Make the two-word edit to the scope list in `docs/architecture/value-lifetime.md`.
- Run the two documentation checks and the targeted test filter above.
- Hand off to review with the filters named, and say that the Release symptom and the silently-wrong-value shape were measured in this ticket rather than taken from the `foreach` fix.
