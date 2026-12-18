description: When D4 code fails while it is running, the error gives a line and column but not the code itself, which is useless when the failure is inside a stored routine or a statement the program built for itself. Make a run-time error carry the source around the failure.
prereq: feat-compile-errors-carry-the-source-they-came-from
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Runtime/Program.cs, src/engine/DAE/Runtime/Stack.cs, src/engine/DAE/Runtime/RuntimeStackWindow.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Debug/SourceUtility.cs, src/engine/DAE/Schema/Operator.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/, tests/DAE.Server.Tests/coverage-manifest.json, docs/architecture/how-an-error-is-reported.md
difficulty: medium
----
## What this builds

The run-time half of "an error carries the source it came from". `2-feat-compile-errors-carry-the-source-they-came-from` built the mechanism - `IContextException`, `SourceUtility.CopyContext`, the uniform `GetDetails` block, the fault round trip - and this ticket fills it in for errors raised while a plan is executing. Nothing new crosses the wire: a `RuntimeException`'s `Context` already travels, and it is already shown.

## What exists today

Read from the tree on 2026-12-18; re-read before changing it, since ticket 2 will have touched some of these lines.

- **`RuntimeException.SetContext(PlanNode)`** fills `Context` with `planNode.SafeEmitStatementAsString()` **only when the node has no line number**. With a line number - the ordinary case - it records the line and position and leaves `Context` null. So the one case that gets text today is the one case where there is no position to show.
- **`PlanNode.Execute`** (`src/engine/DAE/Runtime.Instructions/PlanNode.cs:698`-`:775`) is the single place run-time exceptions are wrapped and placed: `RuntimeException`, `NullReferenceException`, a `DataphorException` that is not already placed, a format/argument/arithmetic failure, and anything else. Each branch calls `program.GetLocation(this, true)`, which reads **the caught node's** `Line` and `LinePos` with the locator of the innermost stack window that has one. It is the only `#if WRAPRUNTIMEEXCEPTIONS` handler in the tree.
- **`Program.Source`** holds the script for a program that has one - `SetSourceContext` stores it whenever the source context carries no locator, which is to say for dynamic and ad-hoc execution - and **falls back to emitting the whole program's code** when it does not. That fallback is what must not run on the error path.
- **`RuntimeStackWindow`** carries an `Originator` plan node and a `Locator`, and `GetOriginatingOperator()` returns the `Schema.Operator` the window was pushed for. `Stack.CurrentLocator` already walks outward for the innermost window with a locator.
- **`Schema.Operator.DeclarationText`/`BodyText`** hold the operator's own text. After `fix-a-nested-compile-hides-the-script-being-compiled` they are also set for an operator loaded from the catalog store, which is what makes the stored-operator case below possible at all.

## The design, settled

### Where the source comes from, in order

A new method on `Program`:

```csharp
/// <summary>The source around the given node, as text to show with an error raised there; null where none is available.</summary>
public string GetSourceContext(PlanNode planNode)
```

1. **The operator the error is inside.** The innermost stack window with an `Originator`, through a new `Stack.CurrentOriginatingOperator` that walks outward the way `CurrentLocator` does. Where that operator has `DeclarationText`, attach **the whole declaration, capped** - see *Why the operator case is not windowed* below.
2. **The program's own script**, for dynamic or ad-hoc execution - a statement the program built and ran. Read the stored script only: add `Program.SourceText` returning the `_source` field verbatim, which is null where the program has no script of its own, so that the error path never triggers `Source`'s whole-program emit. Window it with `SourceUtility.CopyContext(source, planNode.Line)`.
3. **Nothing** - leave `Context` as `SetContext` left it, which for a node with no line is still its emitted statement. Today's behaviour, unchanged.

### Why the operator case is not windowed

For a script, `plan.CompilingOffset` is zero and a plan node's `Line` is the line in that script, so a window round it is right. Inside an operator body it is not that simple, and the reason is already tracked: `bug-an-error-inside-an-operator-body-is-reported-at-the-wrong-line` (backlog) measured it. `PlanNode.SetLineInfo` subtracts `CompilingOffset`, so a node that goes through it carries a line **relative to the operator's declaration** - which is exactly what indexes `DeclarationText`. But two fallback sites in the compiler (`Compiler.cs:1051` and `:11325`) fill a node's position with the raw setters and no subtraction, and **most expression nodes reach the fallback**, so their line is absolute in the script the operator was created from. There is therefore no one offset that is right for every node kind, and guessing one would show lines of the right operator that have nothing to do with the failure - misleading, which is worse than coarse.

So: attach the declaration text from its start, capped at `MaxContextLength`, unnumbered. A routine body is short, the cap bounds it, and it cannot point at the wrong place. Add a new total function beside `CopyContext`:

```csharp
/// <summary>The whole of <paramref name="script"/> as text to show with an error, capped; null where there is nothing to show. Never throws.</summary>
public static string CopySource(string script)
```

Leave a tripwire at the call site, so the improvement is found when it becomes available:

```csharp
// NOTE: the operator's whole declaration rather than the lines around the failure: a node inside an operator body carries
// a line relative to the declaration where SetLineInfo set it and an absolute one where the compiler's two fallback sites
// did (bug-an-error-inside-an-operator-body-is-reported-at-the-wrong-line), so no single offset indexes DeclarationText
// for every node kind. Window this the way the script case is windowed once that is fixed.
```

### Where it is filled

One site: the catch in `PlanNode.Execute`, after `toThrow` has been decided and before `program.ReportThrow()`.

```csharp
// The source the error came from, once the exception to throw is known: built here because this is the one place that
// knows both the failing node and the exception, and only on the error path - nothing above costs the success path
// anything. Guarded on an empty Context so an enclosing frame leaves the innermost frame's source alone, which is the
// one the error was actually raised in.
IContextException contextException = toThrow as IContextException;
if ((contextException != null) && String.IsNullOrEmpty(contextException.Context))
	contextException.Context = program.GetSourceContext(this);
```

The `ControlError` branch rethrows before this and must stay that way: a control-flow signal is not an error and must not pay for one.

## Edge cases & interactions

- **A window with no originator.** `RuntimeStackWindow.GetOriginatingOperator()` casts `Originator` to `AggregateCallNode` unconditionally and throws on the four windows `PushWindow(int)` pushes, whose `Originator` is null. `CurrentOriginatingOperator` must skip those, and must not be the thing that throws - this runs while an error is being described (`bug-a-runtime-error-inside-a-row-or-table-comparison-loses-its-message` is what a throw here costs). Cover it with a case: `ErrorLocationTest` already pushes exactly such a window and asserts the error survives, so extend that fixture rather than writing a new one.
- **An error inside a host-implemented operator** (a C# `ClassDefinition` body): `DeclarationText` is null by design, so rule 1 falls through to rule 2 or 3. By inspection.
- **An error below an operator call, in a node belonging to the caller.** The innermost window with an originator is the operator whose body is running, which is where the failing node is; a node outside any operator call sees no such window and falls to rule 2. By inspection of `CurrentOriginatingOperator`'s walk.
- **An error inside an operator inside a dynamically executed script.** Rule 1 wins - the operator's text is the nearer source - which is the intent.
- **An aggregate operator.** Its text is in four pieces (`DeclarationText`, `InitializationText`, `AggregationText`, `FinalizationText`) and `DeclarationText` alone is only the header. Decide by reading `Schema.AggregateOperator.EmitStatement`, which concatenates the four in order, and attach the same concatenation; say which you did.
- **An application-transaction operator.** Its text comes from `EmitStatement(EmitMode.ForCopy)` of the original, so `DeclarationText` names the AT copy's body. Acceptable and worth one sentence in the architecture page; no test.
- **A cursor's private stack.** Its base window carries the locator of where the cursor was created but no originator, so a failure inside a cursor operation walks outward for the operator the cursor was written in. That is the behaviour `ErrorLocations.d4` already pins for the *locator*, and the source should agree with it. Assert that agreement in the coverage script arm below.
- **A re-thrown exception passing many frames.** The `IsNullOrEmpty` guard means the source is built once, at the innermost frame, and the enclosing frames do no work. Measure nothing here; the guard is the argument.
- **`HasContext()`** returns true whenever the exception has a line, and gates only the locator fill above - leave it alone. The source fill is deliberately not gated on it: the common case is an exception that *has* a line and *no* source, which is the whole point of the ticket.
- **A `DataphorException` of User severity** passes through untouched and is not an `IContextException`, so a user-raised error carries no source. That is right - `raise Error('...')` in D4 is the application's own message - and should be said in the architecture page so it is not re-raised later as a gap.
- **A very long operator body** is cut at `MaxContextLength` from its start, so a failure deep in a long routine shows the routine's opening rather than the failing statement. That is the cost of not windowing, is bounded, and is what the tripwire above is for. State it in the architecture page.
- **Cost on the success path: none**, and the one thing that could have cost something on the error path - `Program.Source` emitting the whole program - is avoided by reading `SourceText`. Say in the handoff that you checked no new call to `Program.Source` was introduced.

## Tests it owes

- **A run-time error inside a stored operator, after a restart, carries the operator's own source** - one case in `tests/DAE.Server.Tests` over a `TestServerInstance` of its own, following `GrantInOperatorReloadTest`. Create an operator whose body fails; stop and start the server so the call loads it from the catalog store; call it; assert the error's `Context` holds the text of the body. This is the case the whole chain exists for, and the only one that shows the source coming from the catalog rather than from the client.
- **A run-time error in a dynamically executed script names that script, at the failing line** - an arm in the coverage script ticket 2 added, or a second script beside it: `Execute` a short script that fails at run time, catch the `Error`, and assert `GetDetailedErrorDescription` holds the failing line with its number. The script case *is* windowed, so this is where the window is pinned. Keep the manifest entry in step.
- **An error under a window with no locator still survives** - extend `ErrorLocationTest`, which already builds that state, with an assertion that describing the error did not replace it.

No test for the application-transaction operator or the host-implemented operator: both are branches the three cases above already cross, and neither has behaviour of its own to pin.

## Documentation

- **Extend `docs/architecture/how-an-error-is-reported.md`** (ticket 2's page) with the run-time half: the three sources in order, that the script case is windowed by the node's line and the operator case is not and why, that a user-raised error carries none, and the application-transaction wrinkle. Re-run `python tools/docs-size-check/check_size.py`; split the page rather than raising the cap if it has outgrown 1,500 words.
- **Migration note**: ticket 2's entry already covers the details text changing. Add a second entry only if what a run-time error's details hold changes in a way that entry does not describe - decide by reading it, and say which you chose.
- `tickets/backlog/bug-an-error-inside-an-operator-body-is-reported-at-the-wrong-line.md` already carries the arm saying this ticket is a fourth reader of an operator-body node's line; check it still describes what you built, and correct it if not.
- No new error code; no compatibility surface moves. If one turns out to, stop and route the question to `blocked/`.

## TODO

- Re-read `PlanNode.Execute`'s handler, `Program.SetSourceContext`/`Source`, `Stack.CurrentLocator` and `RuntimeStackWindow` as ticket 2 left them.
- Add `SourceUtility.CopySource`, `Program.SourceText`, `Stack.CurrentOriginatingOperator` (skipping windows with no originator) and `Program.GetSourceContext`.
- Fill the context in `PlanNode.Execute` at the one site, with the comment above, and the tripwire `NOTE:` at the operator branch.
- Write the three tests.
- Extend the architecture page; run the docs size check and, if an entry is owed, the migration-notes check.
- `dotnet build Dataphor.slnx`, then targeted tests only: the new fixture, `ErrorLocationTest`, the `ErrorLocations` coverage script and the script ticket 2 added, by `--filter`. Name the filters in the handoff.
