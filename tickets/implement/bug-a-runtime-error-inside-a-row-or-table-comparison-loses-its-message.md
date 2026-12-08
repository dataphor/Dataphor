description: When something goes wrong inside a cursor operation or inside a comparison of two rows or two tables, the server throws away the real error and reports an unhelpful internal message instead, so nobody can tell what actually failed.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Runtime/Program.cs, src/engine/DAE/Runtime/Stack.cs, src/engine/DAE/Runtime.Data/CursorValue.cs, src/engine/DAE/Debug/DebugLocator.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/, tests/DAE.Server.Tests/coverage-manifest.json
repro: verified
----
# A runtime error raised where the engine cannot place it loses its message

## What happens

Every error the engine reports carries a source location, and `Program.GetLocation` (`src/engine/DAE/Runtime/Program.cs:441`) builds that location from the *locator* of the stack window that is current when the error is raised. A handful of run-time windows carry no locator, and `GetLocation` passes that null straight into `DebugLocator(DebugLocator, int, int)`, whose first line reads `locator.Locator` (`src/engine/DAE/Debug/DebugLocator.cs`). So building the location raises a `NullReferenceException` of its own, and the `catch` around it replaces the error it was asked to place with

> `Could not determine the current location for program <guid>.`

The original message, and everything below it, is gone from anything a user, a test run or a CI log can see. Only the innermost `NullReferenceException: Object reference not set to an instance of an object.` survives, attributed to the wrong place.

`PlanNode.Execute`'s error handler (`src/engine/DAE/Runtime.Instructions/PlanNode.cs`, lines 700-750) calls `GetLocation` on four of its branches, and the first of them is the one that matters most: *any* `RuntimeException` that has no context yet gets one from `GetLocation`, whatever its severity. So this is not confined to engine-internal failures - an ordinary user-severity error such as a value that will not fit the type it is being converted to is lost the same way.

## Verified reproduction

Measured 2026-12-07 against `bfbd6cd1`, with `dataphor d4 run --in-process` over a copy of the runtime layout's `Libraries` folder.

The error, raised where the engine *can* place it:

```d4
select ToByte(300);
```

> ` The value (300) is outside the range of System.Byte values (file:...t3.d4@2:7)`

The same error raised inside a cursor operation:

```d4
begin
	var LCursor := cursor(table { row { 300 V } } add { ToByte(V) B });
	try
		LCursor.Next();
		var LRow := LCursor.Select();
	finally
		LCursor.Close();
	end;
end;
```

> `Runtime error: Could not determine the current location for program 7fe8d609-....`
> `  caused by: Could not determine the current location for program 7fe8d609-....`
> `  caused by: Object reference not set to an instance of an object.`

The Byte-range message appears nowhere.

## Which constructs are affected

The windows with no locator are the ones pushed through the one-argument `Stack.PushWindow(int count)` (`src/engine/DAE/Runtime/Stack.cs:107`), which builds a `RuntimeStackWindow` through the constructor that leaves `Locator` null; the sibling `PushWindow(int, PlanNode, DebugLocator)` is the one that sets it. All five run-time call sites were confirmed reached by ordinary D4 on 2026-12-07, by a temporary probe that printed a stack trace from that overload while a script did one of each. The probe is reverted and the tree is clean.

| Site | What reaches it |
|---|---|
| `Cursor.SnapshotContext`, `src/engine/DAE/Runtime.Data/CursorValue.cs:154` | **any** `cursor(...)` - the base window of the copied stack the cursor runs its operations on |
| `RowEqualNode.InternalCompare`, `src/engine/DAE/Runtime.Instructions/RowComparisonNodes.cs:240` | `=` and `<>` between two rows |
| `CompoundScalarEqualNode.InternalExecute`, same file, line 485 | the equality the compiler generates for a scalar type whose single representation has more than one property |
| `TableComparisonNode.IsSubset` / `IsSuperset`, `src/engine/DAE/Runtime.Instructions/TableComparisonNodes.cs:189` and `:259` | `=`, `<>` and the four inclusion comparisons between two tables |

A sixth call site, `ServerTransaction.KeyValuesDifferent` (`src/engine/DAE/Server/ServerTransaction.cs:851`), sits inside `#if INCLUDEKEYVALUECOMPARISON`, which nothing defines - dormant, and fixed by the same change.

The cursor arm is the one worth leading with: it is the whole of a construct D4 programs use directly, and its window is current for *every* plan node the cursor's operations execute, not just for the few nodes a generated comparison contains. The comparison arms are narrower than the original ticket implied - the window there encloses only the generated comparison expression (`IsNil(left.C) and IsNil(right.C) or left.C = right.C` per column), whose nodes are column reads and built-in equalities. Several attempts to raise an error from inside one of those from D4 failed: a conversion between differing column types is hoisted out of the window by `DetermineDataType`, a user-defined `=` for a scalar type cannot be declared because the one generated from the representation already occupies the signature, and a table-valued column's rows are materialised before the comparison runs. What *was* observed there is an engine-internal failure: `bug-row-equality-change-breaks-implicitconversions` destroyed one of the rows being compared, and the resulting read of a disposed row inside the comparison reported this message instead of a nil-value one. That is why the comparison arms are covered by a test at the C# layer below rather than by a D4 script.

## The same dereference from the debugger - unconfirmed

`Debugger.ShouldBreak` (`src/engine/DAE/Debug/Debugger.cs:360`) calls `GetCurrentLocation()`, and so `GetLocation`, for every breakable plan node while at least one breakpoint is set. On the face of it, a breakable node reached while one of these windows is current would therefore fail the *breakpoint check* rather than an error report - which would end the debugged program with this message instead of running it. A probe on 2026-12-07 did not trigger it: with a debugger started, a process attached and a breakpoint set that matched nothing, a cursor loop ran to completion, both plain and with a D4 operator in its restriction. Either no breakable node runs while those windows are current, or the attach-and-execute path used in the probe does not yield the way a real debugging session does. What would confirm or dismiss it: a breakpoint actually hit inside a cursor operation, or instrumenting `Debugger.ShouldBreak` to record the current window's locator per call. Not a reason to widen this ticket - the fix below removes the dereference for every caller - but worth a sentence in the handoff either way.

## The fix

One site, three parts. The no-locator windows are **correct** and are not what to change: each is the implementation detail of a single operator, or the base of a stack a cursor was handed, and none of them is a call into D4 code with a source of its own. Pushing a locator into the four comparison sites would also put work on a hot path - every row comparison - for information the window list already holds.

**1. Resolve the locator by walking outward.** `GetLocation` should use the locator of the innermost window that *has* one, falling back to the program's own `Locator` when none does. This is a correctness point and not only a precision one: a plan node inside an operator body carries a line relative to that operator's own `create operator` line (`Plan.CompilingOffset`), so combining it with the enclosing *program's* locator would report a line of one source text against the name of another. Walking outward finds the operator's window and reports the right line, which is what already happens for any error raised outside one of these windows.

`StackWindowList`'s indexer is reversed - `_windows[0]` is the innermost window (`src/engine/DAE/StackWindow.cs`) - so the walk runs forward from zero. Add it to `Alphora.Dataphor.DAE.Runtime.Stack`, which is where `_windows` is reachable:

```csharp
/// <summary>The locator of the innermost window that has one, or null when no window on the stack carries one.</summary>
public DebugLocator CurrentLocator { get; }   // walks _windows[0..Count), returns the first non-null Locator
```

The normal path stays O(1): the current window has a locator and the loop ends at index zero. Only the no-locator windows pay a walk, and they are one or two deep.

`Program.Locator`'s getter builds a locator when `_locator` is null, so the fallback never produces a null of its own.

**2. A failure to place an error must not replace it.** `GetLocation`'s `catch` turns *any* failure into a `ServerException` that is thrown in place of the error being reported. It should return a best-effort locator instead - the program locator with line and position `-1`, which is what `Program.Locator` itself falls back to - with a comment saying why: losing precision in the reported position is acceptable, losing the error is not.

That leaves `ServerException.Codes.CouldNotDetermineProgramLocation` (106201) unreferenced. **Leave the code and its resource string in place**: error codes are a compatibility surface, and its sibling `CouldNotDetermineProcessLocation` (106198) is already unreferenced. `Program.SafeGetCurrentLocation` likewise becomes a guard over something that no longer throws; leave it - it is a public member and costs nothing.

**3. Give the cursor's snapshot window the locator of the context that made it.** `Cursor.SnapshotContext` builds a brand-new `Stack` and pushes its base window, so there is nothing for the walk in part 1 to find and it falls back to the program's locator. For a cursor created at the top level of a script that is the right answer; for one created inside a D4 operator it is the wrong-line case part 1 exists to avoid, because the cursor's plan nodes carry lines relative to that operator. The locator wanted is the one current in the program's *own* stack at snapshot time, which is live at that moment:

```csharp
_context.PushWindow(0, null, program.Stack.CurrentLocator ?? program.Locator);
```

This is also why part 1 cannot be replaced by "make every site pass a locator": at this site there is no enclosing window to inherit from until the program's own stack is consulted, and the four comparison sites are better served by the walk. Pushing with a null originator is the existing shape - `Program.Start` does it.

## Tests

**The reproduction, as a D4 coverage script.** A new script under `tests/libraries/TestFramework.Coverage.Scripts/Documents/` with a `{"script": "<Name>", "status": "pass"}` entry in `tests/DAE.Server.Tests/coverage-manifest.json` (entries are sorted by script name in ordinal order). Documents are discovered from the folder, so the library's `.d4l` needs nothing. The script name is yours to pick; `ErrorLocations` leaves room for a second arm later. The form below is verified to fail today, raising `The error raised inside a cursor operation was reported as: Object reference not set to an instance of an object. ... Could not determine the current location for program ...`. `LCursor.Next()` goes inside an `if` so that the script does not also emit the `Possibly incorrect use of expression as a statement.` warning a bare call does.

```d4
// An error raised while a stack window with no locator is current must keep its own message. The copied stack a
// cursor runs its operations on has such a window as its base, so every error raised inside a cursor operation was
// replaced by "Could not determine the current location for program <guid>"
// (bug-a-runtime-error-inside-a-row-or-table-comparison-loses-its-message).
begin
	var LMessage := '';
	try
		var LCursor := cursor(table { row { 300 V } } add { ToByte(V) B });
		try
			if LCursor.Next() then
				var LRow := LCursor.Select();
		finally
			LCursor.Close();
		end;
	except
		on E : Error do
			LMessage := E.GetErrorDescription();
	end;
	if IndexOf(LMessage, 'outside the range of System.Byte values') < 0 then
		raise Error('The error raised inside a cursor operation was reported as: ' + LMessage);
end;
```

**The comparison arms, as one NUnit case** in `tests/DAE.Server.Tests`. The four comparison sites have no error a D4 script can raise inside them today, as measured above, so the layer that covers them is the one they share: a window pushed with no locator, and a real plan node raising under it. Nothing is mocked - `ServerPlan.Program` is public and `(ServerProcess)Process` is the existing idiom in that project - so the state can be built exactly as `RowEqualNode.InternalCompare` builds it. Sketch; the API calls are yours to settle:

```csharp
var plan = (ServerExpressionPlan)Process.PrepareExpression("ToByte(300)", null);
var program = plan.Program;
program.Start(null);
try
{
	program.Stack.PushWindow(0);              // what RowEqualNode.InternalCompare does
	try
	{
		// assert: the error keeps its own Byte-range message, and the location it carries names
		// the program rather than failing to be built at all
	}
	finally { program.Stack.PopWindow(); }
}
finally { program.Stop(null); }
```

One case, not four: the four sites differ only in which operator pushed the window.

## Documentation

**A migration-notes entry is owed** - the error reported for an affected failure changes, and `Program.GetLocation` is a public member whose behaviour changes (it no longer throws). File it on one page, not two: `docs/migration-notes/d4-language.md` owns error codes and is the page an application would be searched against, with `Look for` naming `106201` and `Could not determine the current location`. Run `python tools/docs-migration-notes/check_notes.py` after adding it.

**No architecture-page text.** `docs/architecture/sessions-processes-plans.md` owns locators and the debugger and is 1,491 words against its 1,500-word cap, so a sentence there means splitting the page - not something a defect fix should do. The rule that a location is resolved by walking outward to the innermost window carrying a locator belongs in a comment at `Program.GetLocation` instead.

## Not in scope

`bug-an-errors-underlying-cause-is-lost-reaching-a-client` (in `fix/`) is a different loss at a different site - `DataphorFaultUtility` dropping inner exceptions on the way to a client. The two are independent; neither blocks the other.

## TODO

- Add `CurrentLocator` to `Alphora.Dataphor.DAE.Runtime.Stack`: walk `_windows` from index 0 outward for the first `RuntimeStackWindow` with a non-null `Locator`, return null when none has one. Note at `PushWindow(int count)` that the windows it pushes are an operator's implementation detail with no source of their own, and that `Program.GetLocation` walks outward for their locator.
- Change `Program.GetLocation` to build its `DebugLocator` from `_stack.CurrentLocator ?? Locator`.
- Change `Program.GetLocation`'s `catch` to return `new DebugLocator(DebugLocator.ProgramLocator(_iD), -1, -1)` rather than throwing, with a comment saying that this is called to *place* the error being reported and must never replace it.
- Leave `ServerException.Codes.CouldNotDetermineProgramLocation` and its resource string in place; leave `SafeGetCurrentLocation` as it is.
- Change `Cursor.SnapshotContext` to push the snapshot stack's base window with `program.Stack.CurrentLocator ?? program.Locator`.
- Leave the four comparison call sites of `PushWindow(int)` unchanged.
- Add the D4 coverage script with the reproduction above, and its `pass` entry in `coverage-manifest.json`.
- Add the single NUnit case pinning the comparison arms.
- Add the migration-notes entry to `docs/migration-notes/d4-language.md` and run `python tools/docs-migration-notes/check_notes.py`.
- `dotnet build Dataphor.slnx`, then targeted tests only: the new NUnit case by name, the new coverage script by name, and the existing coverage scripts for the areas touched - `CursorLibrary`, `Cursors`, `RowLibrary`, `TableLibrary`, `Types.CompoundEquality`, `ImplicitConversions` - with `--filter`. Name the filters used in the handoff.
- Say in the handoff whether the debugger arm above was looked at again, and that the row and table comparison arms are covered by the NUnit case rather than by a D4 script, with the reason.
