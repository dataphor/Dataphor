description: An error that went wrong inside a cursor operation used to be thrown away and replaced by an unhelpful internal message; it now keeps its own message and points at the source it was written in.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime/Stack.cs, src/engine/DAE/Runtime/Program.cs, src/engine/DAE/Runtime.Data/CursorValue.cs, src/engine/DAE/Server/ServerException.cs, tests/DAE.Server.Tests/ErrorLocationTest.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorLocations.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/migration-notes/d4-values.md, tools/docs-migration-notes/pages.tsv
----
# An error raised where the engine could not place it kept nothing but a nil message

## What was wrong, in one paragraph

Every error the engine reports carries a source position, and `Program.GetLocation` built it from the locator of the stack window current when the error was raised. A handful of run-time windows carry no locator, and the old code passed that null straight into `DebugLocator(DebugLocator, int, int)`, whose first act is to read `locator.Locator`. So the code that was asked to *place* an error threw a `NullReferenceException` of its own, and its `catch` replaced the error - and everything under it - with `Could not determine the current location for program <guid>`. The window at the base of the private stack a cursor runs its operations on is one of those, so *every* error raised inside a cursor operation was lost this way, at any severity.

## What was changed

Three parts, as the implement ticket set out.

**`Stack.CurrentLocator`** (`src/engine/DAE/Runtime/Stack.cs`) walks the window list from the innermost window outward and returns the first locator it finds, or null. The window list is indexed innermost-first, so the usual case costs one iteration.

**`Program.GetLocation`** (`src/engine/DAE/Runtime/Program.cs`) builds its locator from `_stack.CurrentLocator ?? Locator`, and its `catch` now returns `new DebugLocator(DebugLocator.ProgramLocator(_iD), -1, -1)` instead of throwing - with a comment saying that this is called to place the error being reported and must therefore never replace it. `GetCurrentLocation` and `SafeGetCurrentLocation` are untouched.

**`Cursor.SnapshotContext`** (`src/engine/DAE/Runtime.Data/CursorValue.cs`) pushes the base window of the cursor's private stack with `program.Stack.CurrentLocator ?? program.Locator`, so an error inside a cursor operation is reported against the source the cursor was written in rather than against whatever program happens to be executing the operation.

The four `PushWindow(int)` call sites in the row, compound-scalar and table comparison nodes are unchanged, as are `ServerException.Codes.CouldNotDetermineProgramLocation` (106201) and its resource string. A `NOTE:` at that code now says nothing raises it, why, and why it is kept.

## How to check it by hand

With `dataphor d4 run --in-process` over a *copy* of the runtime layout's `Libraries` folder:

```d4
begin
	var LCursor := cursor(table { row { 300 V } } add { ToByte(V) B });
	try
		if LCursor.Next() then
			var LRow := LCursor.Select();
	finally
		LCursor.Close();
	end;
end;
```

Before: `Runtime error: Could not determine the current location for program <guid>` over a bare `Object reference not set to an instance of an object.` Now: ` The value (300) is outside the range of System.Byte values (file:...@2:53)` - the right message, the right file, the right line and column. Put the same block in an operator body and the error is reported against that operator's own source.

## Tests added

| Test | What it verifies |
|---|---|
| `tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorLocations.d4`, first case | the reproduction: an error raised inside a cursor operation keeps its own message. Fails against the unfixed engine with the "Could not determine the current location" text |
| the same script, second case | that an error inside a cursor created in an *operator body* is reported at the same place as the same error raised directly in that body, on the same line of it - which is what part three decides. Measured to fail with part three reverted (reported at line 73 against the direct arm's 143) and to pass with it |
| `tests/DAE.Server.Tests/ErrorLocationTest.cs` | the comparison arms, at the layer all four share: a window pushed with `PushWindow(0)` and a real plan node raising under it. Measured to fail against the unfixed engine - the `NullReferenceException` out of `GetLocation` reaches the caller |

A `pass` entry for `ErrorLocations` is in `tests/DAE.Server.Tests/coverage-manifest.json`, in script-name order; the script needs no preamble, no timeout and no `.d4l` change.

## What was run

`dotnet build Dataphor.slnx` - clean, no new warnings. Then, with `--filter`:

- `ErrorLocationTest`, `CoverageScripts.ErrorLocations` - the two new tests.
- `CoverageScripts.CursorLibrary`, `Cursors`, `RowLibrary`, `TableLibrary`, `Types.CompoundEquality`, `ImplicitConversions` - the coverage scripts for the areas the change touches, as the implement ticket listed.
- `CoverageScripts.DebugBreakpoints`, `DebugStepping` - added to that list, because they are the tests that read the *output* of `GetLocation`: both assert locators and lines inside operators they create, and `DebugStepping` reads the error of a program stopped on an error.
- `CursorTest`, `ContainerValueOwnershipTest`, `DebuggerSessionTest` - the C# fixtures over the cursor and debugger code the change touches.

10 passed, then 14 passed, then 2 passed on a re-run after the final comment-only edit. Nothing skipped, nothing failed. No pre-existing failure was met, so `tickets/.pre-existing-error.md` was not written.

## Documentation

A migration-notes entry landed, with its `pages.tsv` line; `python tools/docs-migration-notes/check_notes.py` reports 257 entries on 19 pages, 0 errors.

**It is on `docs/migration-notes/d4-values.md`, not the `d4-language.md` the implement ticket named.** The reason is measured: `d4-language.md` stood at 3,893 words against the record's 4,000-word gate, so an honestly written entry would have broken it, and the record's own rule is to split a page *before* the append that would - a twenty-entry page split is not something a defect fix should do. `d4-values.md` was at 1,797 words and its declared scope names cursors, which is what an application would be searched for here; the entry's `Look for` cell carries `106201` and `Could not determine the current location` either way. Worth a reviewer's eye: if the right answer is a third child of `d4-language.md`, that is a ticket, not an edit.

No architecture-page text, as the implement ticket directed: `docs/architecture/sessions-processes-plans.md` owns locators and is 1,491 words against its 1,500-word cap. The rule that a location is resolved by walking outward is a comment at `Program.GetLocation` instead.

## Known gaps and things a reviewer should look at

**The debugger arm is resolved by construction, not by a new measurement.** The implement ticket flagged an unconfirmed concern: `Debugger.ShouldBreak` calls `GetCurrentLocation()` for every breakable plan node while any breakpoint is set, so a breakable node reached while one of these windows was current would have failed the *breakpoint check* rather than an error report. `GetLocation` can no longer throw for any caller, so there is nothing left to confirm; `ShouldBreak` was read again (`src/engine/DAE/Debug/Debugger.cs:350`) and the `GetCurrentLocation` result is only compared field by field there. No new probe was run.

**The row and table comparison arms are covered by the C# case rather than by a D4 script, and the reason is a measurement rather than a preference.** No error a D4 script can raise reaches those windows: a conversion between differing column types is hoisted out of the generated comparison by `DetermineDataType`, a user-defined `=` for a scalar type cannot be declared because the one generated from its representation already occupies the signature, and a table-valued column's rows are materialised before the comparison runs. What was observed inside one was an engine-internal failure. If a reviewer finds D4 that does raise inside a generated comparison, that is the better test and this one can go.

**A separate, pre-existing defect was met while measuring part three, and is filed rather than fixed.** The line reported for an error raised by an *expression* inside an operator body overshoots by one less than the operator's declaration line - a seventeen-line file reports line 25 - because two fallbacks in `Compiler.cs` fill in a node's position with the raw setters instead of `SetLineInfo`, which is what subtracts `Plan.CompilingOffset`. Verified, and filed as `tickets/backlog/bug-an-error-inside-an-operator-body-is-reported-at-the-wrong-line.md`; it is not this ticket's site, and its fix moves the reported line of every expression in every operator body at once, which the debugger and three coverage scripts are calibrated against.

That defect interacts with part three in a way a reviewer should understand rather than be surprised by. Where an operator is declared in the very script that calls it, the two bugs used to cancel: without part three the cursor arm fell back to the calling program's locator, whose line is 1, so the absolute node line came out right by accident, while the same error raised directly in that operator body overshot. With part three both overshoot, consistently, and both become right the moment the filed defect is fixed. Part three is still the right change - it names the source the failing expression was actually written in, which the fallback does not for an operator in a library document called from somewhere else - and the second case of `ErrorLocations` asserts that the two arms *agree* rather than asserting a line, so it stays correct after that fix and will not have to be revisited.

**Two conditional notes, for the index rather than for action.** Neither was filed, and both are at their code site in the doc comments rather than as separate `NOTE:` tags: `Stack.CurrentLocator`'s walk is one iteration on the normal path and runs per placed error, and per breakable node while a debugger has a breakpoint set, which the property's own remarks state; and `GetLocation`'s `catch` now swallows anything, which is deliberate and said there - the only operations inside it are field reads and a constructor.
