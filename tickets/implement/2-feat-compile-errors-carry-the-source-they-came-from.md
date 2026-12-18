description: When D4 code fails to compile, the error gives a line and column but not the code itself, which is useless when the code is something the user never saw. Make a compile error carry the few lines of source around the failure, all the way to the screen.
prereq: fix-a-nested-compile-hides-the-script-being-compiled
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/DAEException.cs, src/engine/DAE/Debug/SourceUtility.cs, src/engine/DAE/Compiling/CompilerException.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Contracts/DataphorFault.cs, src/engine/DAE/Contracts/DataphorFaultUtility.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/, tests/DAE.Server.Tests/coverage-manifest.json, docs/architecture.md, docs/migration-notes/d4-language.md
difficulty: medium
----
## What this builds

The whole mechanism for "an error carries the source it came from", and the compile-time half of its use. The run-time half is `feat-errors-carry-the-source-they-came-from`, which depends on this and reuses every piece of it.

Do not port GitHub pull request #40 (2017, unmerged): it calls `Debugger.Break()` in a catch block, re-emits the statement on every error whether or not the real source is available, and adds an unused resource string.

## What exists today

Read from the tree on 2026-12-18.

- `CompilerException` (`src/engine/DAE/Compiling/CompilerException.cs`) carries `Line`, `LinePos` and `Locator` and no source text. It implements `ILocatorException`.
- `RuntimeException` (`src/engine/DAE/Runtime/RuntimeException.cs`) already has a `Context` string, and a `GetDetails` override that **replaces** the base class's details with `"Exception occurred while executing the following code: " + context`. `SetContext(PlanNode)` fills it with the node's emitted statement, but only when the node has no line number; with a line number it records the line and leaves `Context` null.
- `DataphorFault` has a `Context` member and `DataphorFaultUtility` copies it from a `RuntimeException` on the way out and rebuilds it on the way back. A `CompilerException` has nothing to copy.
- `Plan.SourceContext` holds the script being compiled; after `1-fix-a-nested-compile-hides-the-script-being-compiled` it also holds it on the catalog-load and application-transaction paths.
- Both clients show `ExceptionUtility.DetailedDescription`, which prints `GetDetails()` under a `---- Details ----` heading: `src/windows/Frontend.Client.Windows/Forms/ExceptionForm.cs:179` and `ErrorListView.cs:299`. The D4 operator `System.Diagnostics.GetDetailedErrorDescription` returns the same text. **So `GetDetails()` is the single place the source has to reach for every consumer that shows details.**

## The design, settled

### One member on both exception types

A new interface beside `ILocatorException` in `src/engine/DAE/DAEException.cs`:

```csharp
/// <summary>An exception that can carry the source text the error came from.</summary>
public interface IContextException
{
	/// <summary>The source around the position this error was raised at, as text to show a person; null where none was available.</summary>
	string Context { get; set; }
}
```

`RuntimeException` already satisfies it - declare the interface on it and change nothing else. `CompilerException` gains the same `Context` property. Keep the name `Context`: it is what `RuntimeException` and `DataphorFault` already call it, and renaming either is a public-surface break for no gain.

### How much text

A **window** around the failing line, not the whole script: a whole script on every error is unbounded, and a machine-built statement can be one 50 KB line. A new total function beside `SourceUtility.CopySection`:

```csharp
/// <summary>
/// The lines of <paramref name="script"/> around <paramref name="line"/>, numbered, as the source to show with an error
/// raised there. Returns null where there is nothing useful to show, and never throws.
/// </summary>
public static string CopyContext(string script, int line)
```

- `ContextLines = 2`, so up to five lines: the failing line with two either side, clamped to the script.
- `line < 1` (the error has no position): the first `ContextLines * 2 + 1` lines.
- A line beyond the end of the script: clamp to the last lines rather than returning nothing. A position that does not match the text is the failure mode this has to survive, not refuse.
- Each line is prefixed with its 1-based number, and truncated at `MaxContextLineLength = 500` characters with a trailing `...`.
- The whole result is capped at `MaxContextLength = 2000` characters, cut on a line boundary.
- Handles `\r\n`, `\n` and a lone `\r`, and leaves no stray `\r` on an output line.
- **Wrapped so that it cannot throw.** This runs while an error is being reported; a throw here replaces the error it was asked to describe, which is exactly the shape of `bug-a-runtime-error-inside-a-row-or-table-comparison-loses-its-message`. Return null on any failure, the way `PlanNode.SafeEmitStatementAsString` does.

No caret under the column: the clients show details in a proportional font, so a caret would not line up with anything.

### Where it is filled, and when

Nothing on the success path builds a context. Two fill points, both on the error path and both **while the exception's `Line` is still relative to the script**:

1. **The two `catch (CompilerException exception)` blocks** in `Compiler.cs` - `InternalCompileStatement` at `:1008` and the expression one at `:11656` - beside the `Locator` fill they already do. Guard on `String.IsNullOrEmpty(exception.Context)` so the innermost catch wins and the outer ones leave it alone, the way the existing locator fill does.

2. **A pass over the message list in `Compiler.Compile`**, immediately *before* `plan.Messages.SetLocator(...)` at `:666`. Most compile errors never pass a catch: `Compile` collects them into `plan.Messages` and `CheckCompiled` throws the first one later, and a warning is added to the list directly. So mirror `CompilerMessages.SetLocator` with a `SetContext(string script)` that fills every `IContextException` in the list that has none, and call it with the effective source context captured around the push.

**The order matters and must be commented.** `LocatedExceptionExtensions.SetLocator` shifts every message's `Line` into the locator's document (`Line += locator.Line - 1`). After that it no longer indexes the script, so a window taken from it would show the wrong lines. Fill the context first, then set the locator.

### Where it is shown

A shared formatter beside the interface, so both exception types read identically:

```csharp
public static string AppendContext(string details, string context)
```

returning `details` unchanged where `context` is empty, and otherwise `details`, a blank line where `details` is non-empty, `Source:` and the context block. Then on both exception types:

```csharp
public override string GetDetails()
{
	return LocatedExceptionExtensions.AppendContext(base.GetDetails(), _context);
}
```

This **appends** where `RuntimeException.GetDetails` used to replace, so details the base class supplies are no longer dropped, and the old wording "Exception occurred while executing the following code:" is gone in favour of one wording for both. Both are changes a user sees: migration note.

### The trip to the client

- `DataphorFaultUtility.ExceptionToFault`: one `IContextException` check after the per-type blocks, replacing the `fault.Context = runtimeException.Context` line. Setting it for compiler exceptions needs no new member - `DataphorFault.Context` already exists, so **the WCF contract shape does not change**. Update the `// RuntimeException` comment above the member in `DataphorFault.cs`, which now names both.
- `FaultToException`: the `CompilerException` case gains `Context = fault.Context` in the object initializer beside `Locator`. No new constructor.
- Compile errors reach a client two ways and both are covered by the above: as a thrown fault from `DataphorService`, and as `descriptor.Messages` - `RemoteServerProcess.cs:176` and `:245` send `plan.Messages` through `ExceptionsToFaults`. A D4 `Error` *value* crosses through the same utility (`Streams/Conveyor.cs:535`), so it carries the source too.

### Cost

Zero on the success path: both fill points are in a catch or in the post-compile pass that only touches a non-empty message list, and the window is cut from a string already in hand.

## Edge cases & interactions

- **Line beyond the script, line 1, last line, no trailing newline, empty script, null script, one-line script, a script of only newlines.** Covered by the unit test over `CopyContext` below - these are the cases that decide whether an error survives being described.
- **An overlong single line** (a generated statement): the per-line cap. Same test.
- **A context already set, from an inner compile.** The `IsNullOrEmpty` guard; the innermost position is the useful one.
- **An exception wrapped in a plain `DataphorException`.** `DataphorException(Exception)` copies `GetDetails()` into its own `_details` field, so a wrapped context-carrying exception flattens the source into `Details` and the copy carries no `Context` of its own - no double append, because `ExceptionToFault` copies the `Details` *field* and not `GetDetails()`. Confirm by inspection and say so; do not "fix" it.
- **A fault round trip must not append twice.** `fault.Details` is the field, so the rebuilt exception's `GetDetails()` appends once. The client-stack test below is what proves it.
- **Non-fatal errors and warnings** both live in `plan.Messages` and both get a context from the list pass; a warning showing its source is wanted, not a bug.
- **`ParserMessages` merged into `plan.Messages`** (`LoadPersistentObject`, `ServerScript`) hold `SyntaxException`s, which are not `IContextException` and are skipped. Out of scope here; parked as `feat-a-parse-error-carries-the-text-it-was-parsing`.
- **`StatementChangeCheck`** watches that compiling leaves the caller's statement unchanged. Nothing here mutates a statement; the check runs on every `tests/DAE.Server.Tests` pass and will say otherwise if that is wrong.
- **The plan cache** hands a reused plan a fresh `SourceContext`; compile errors happen before a plan is cached (`AddCachedPlan` is only reached when `!plan.Messages.HasErrors`), so a cached plan never carries a stale context for a compile error.
- **Memory.** The context is held on the exception for its lifetime, capped at 2000 characters. A plan's message list can hold many; the cap is what bounds it.

## Tests it owes

- **`CopyContext` boundaries, one unit fixture in `tests/DAE.Server.Tests`.** No server: this is a pure function over a string, and its branches are where an error gets lost. One case per boundary listed above, as a case source rather than a case each.
- **A compile error in a statement passed as a string carries its source** - a new D4 coverage script in `tests/libraries/TestFramework.Coverage.Scripts/Documents/`, which is the lowest layer that shows it. `Execute('<a statement that will not compile>')` inside `try ... except on E : Error do`, then `E.GetDetailedErrorDescription()`, asserting the details hold the offending text. Follow `ErrorLocations.d4` for the idiom and the header comment, and add the manifest entry to `tests/DAE.Server.Tests/coverage-manifest.json` in the same commit, sorted by script name.
- **The source survives the trip to a client** - one case on `ClientStackTestFixture`: prepare a statement that will not compile through `ClientProcess` and assert the context is on the exception the client stack raises. This is the only layer that shows the fault round trip, and `tests/DAE.Server.Tests/DataphorFaultChainTest.cs` is the pattern for reading a round-tripped fault.

Nothing for the two clients' dialogs: both already print `GetDetails()` through `DetailedDescription` and a test of that is a test of wiring.

## Documentation

- **New architecture page `docs/architecture/how-an-error-is-reported.md`**, with a one-line pointer section in the short root `docs/architecture.md` beside *Sessions, processes, plans*. What it says: where an error's position comes from (the locator of the innermost stack window that has one, and the compiler's source-context stack), what source text is attached and where it comes from, how much, that it is built only on the error path, and where it is shown - `GetDetails`, the two client dialogs, `GetDetailedErrorDescription`, and the fault's `Context`. Cap 1,500 words; run `python tools/docs-size-check/check_size.py`. Do not put this text in `docs/architecture.md` itself. `docs/architecture/sessions-processes-plans.md` is at 1,491 words and cannot take it either.
- **Migration note, same commit**, on `docs/migration-notes/d4-language.md` (the page that owns error codes and what an error carries) unless a sub-page of it fits better: the details text of a run-time error no longer replaces the error's own details and is worded differently, and a compile error now carries source text where it carried none. `Look for` has no literal an application contains - use the `nothing literal - <how to tell instead>` form, naming the old wording as what a program parsing the details text would have matched. Then `python tools/docs-migration-notes/check_notes.py`.
- No new error code, and none of the compatibility surfaces move. If the WCF fault shape turns out to need a new member after all, stop and route that question to `blocked/`.

## TODO

- Add `IContextException` and `AppendContext` to `src/engine/DAE/DAEException.cs`; declare the interface on `RuntimeException`, add `Context` to `CompilerException`.
- Add `SourceUtility.CopyContext` with the three constants and the no-throw wrapper.
- Add `CompilerMessages.SetContext`; fill the context in the two catches and in `Compiler.Compile` before `SetLocator`, with the ordering comment.
- Override `GetDetails` on both exception types through `AppendContext`; delete the replacing behaviour in `RuntimeException.GetDetails`.
- Fault: the `IContextException` arm in `ExceptionToFault`, `Context` in the `CompilerException` arm of `FaultToException`, the comment in `DataphorFault.cs`.
- Write the three tests and the manifest entry.
- Write the architecture page and the pointer; add the migration-notes entry; run both docs checks.
- `dotnet build Dataphor.slnx`, then targeted tests only: the new unit fixture, the new coverage script, the new client-stack case, `DataphorFaultChainTest` and `ErrorLocationTest`, by `--filter`. Name the filters in the handoff.
