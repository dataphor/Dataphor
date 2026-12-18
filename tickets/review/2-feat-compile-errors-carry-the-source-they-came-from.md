description: When D4 code fails to compile, the error gave a line and column but not the code itself, which is useless when the code is something the user never saw. A compile error now carries the few lines of source around the failure, all the way to the screen.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/DAEException.cs, src/engine/DAE/Debug/SourceUtility.cs, src/engine/DAE/Compiling/CompilerException.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Runtime/RuntimeException.cs, src/engine/DAE/Contracts/DataphorFault.cs, src/engine/DAE/Contracts/DataphorFaultUtility.cs, tests/DAE.Server.Tests/ErrorSourceWindowTest.cs, tests/DAE.Server.Tests/CompileErrorSourceClientTest.cs, tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorSource.d4, tests/DAE.Server.Tests/coverage-manifest.json, docs/architecture/how-an-error-is-reported.md, docs/migration-notes/d4-language.md
difficulty: medium
----
## What landed

The whole mechanism for "an error carries the source it came from", and the compile-time half of its use. The run-time half is `feat-errors-carry-the-source-they-came-from`, which depends on this and reuses every piece.

GitHub pull request #40 (2017, unmerged) was **not** ported, as the ticket said: nothing calls `Debugger.Break()`, the source is attached only where real source text is available, and no resource string was added.

### The mechanism

- **`IContextException`** in `src/engine/DAE/DAEException.cs`, beside `ILocatorException`: one member, `string Context { get; set; }`, the source text the error came from. `RuntimeException` already had a `Context` property and now declares the interface; `CompilerException` gains the same property. The name `Context` is kept because `RuntimeException` and `DataphorFault` already use it.
- **`LocatedExceptionExtensions.AppendContext(details, context)`** in the same file: returns `details` unchanged where there is no context, otherwise the details, a blank line where the details are non-empty, `Source:` and the context block. Both exception types override `GetDetails()` through it.
- **`SourceUtility.CopyContext(script, line)`** in `src/engine/DAE/Debug/SourceUtility.cs`, with `ContextLines = 2`, `MaxContextLineLength = 500` and `MaxContextLength = 2000`. The window is **clamped to the script rather than slid along it** - a failing line near either end carries fewer than five lines; the ticket's wording ("the failing line with two either side, clamped to the script") is what the code does, and the first draft that slid the window to keep five lines was changed to match. A line past the end clamps to the last line, a line of -1 shows the first window's worth, `\r\n`, `\n` and a lone `\r` are all line breaks, and the whole function is wrapped so that it cannot throw.
- **Fill points**: the two `catch (CompilerException)` blocks in `Compiler.cs` (`InternalCompileStatement`, `InternalCompileExpression`), guarded on `String.IsNullOrEmpty(exception.Context)` so the innermost catch wins; and a new `CompilerMessages.SetContext(script)` pass in `Compiler.Compile`, called with the effective source context (`sourceContext ?? plan.SourceContext`, now captured in a local) **before** `SetLocator`, with the ordering commented at both ends.
- **The fault**: `ExceptionToFault` copies `Context` off any `IContextException` in one arm that replaces the old `RuntimeException`-only line; `FaultToException`'s `CompilerException` case gains `Context = fault.Context`. `DataphorFault` gains only a comment - **no new member, so the WCF contract shape is unchanged**.

### Documentation

- New architecture page `docs/architecture/how-an-error-is-reported.md` (1,157 words of the 1,500 cap), with a pointer section in `docs/architecture.md` beside *Sessions, processes, plans* **and** a line in `docs/README.md` - the link check's `--index-coverage` rule requires the second, and the ticket named only the first.
- Migration-notes entry on `docs/migration-notes/d4-language.md`, with its `pages.tsv` line, and the entry count in `tools/docs-migration-notes/README.md` bumped 382 → 383.
- All five docs checks pass: `check_size.py`, `check_notes.py`, `check_links.py --installed-set … --index-coverage`, `check_d4.py`, `check_quotes.py`, plus `path-hygiene-check` and the migration-notes tool's own unit tests.

## How to see it work

A statement a program built for itself, compiled as a string:

```
Execute
(
    'begin
        var LNeighbour := 1;
        var LFailure := NoSuchIdentifier;
    end;'
);
```

The error's details now read

```
Source:
1: begin
2:              var LNeighbour := 1;
3:              var LFailure := NoSuchIdentifier;
4:          end;
```

which reaches a person through `ExceptionUtility.DetailedDescription` - the Windows client's exception dialog and error list, the IDE's exception form, the D4 operator `System.Diagnostics.GetDetailedErrorDescription`, the server log, and a library's `SuspectReason`.

## Tests added

| Test | What it verifies |
|---|---|
| `tests/DAE.Server.Tests/ErrorSourceWindowTest.cs`, `TheWindowAroundAPosition` (16 cases) | `CopyContext` over every boundary: a line in the middle, the first line, the last line, a line past the end, no position at all, a position of zero, a one-line script, a trailing line break, no trailing line break, the three line-break spellings and a mix of them, an empty script, a null script, a script of nothing but line breaks, and an overlong line. Expected text in full, because the format is what a person reads. |
| the same fixture, `TheWholeWindowIsCutOnALineBoundary` | the 2,000-character cap drops the fifth line whole rather than cutting one part-way. |
| the same fixture, `TheSourceIsAppendedToWhateverDetailsTheErrorAlreadyHad` | `AppendContext`'s four branches - this is the half that changed `RuntimeException`'s behaviour as well as `CompilerException`'s, since the run-time one used to *replace* its details. |
| `tests/libraries/TestFramework.Coverage.Scripts/Documents/ErrorSource.d4` (+ manifest entry, `"status": "pass"`) | the lowest layer that shows the feature: a compile error from a string passed to `Execute` carries error code 105167, a `Source:` heading, the line **above** the failing one (which the error's own message cannot supply) and the line numbering. |
| `tests/DAE.Server.Tests/CompileErrorSourceClientTest.cs` | the fault round trip: a client preparing a statement that will not compile reads the source off the `CompilerException` its plan's `Messages` rebuilds, and `GetDetails()` holds `Source:` exactly once - the double-append check. |

No test for the two client dialogs: both already print `GetDetails()` through `DetailedDescription`, and a test of that is a test of wiring.

## What was run

`dotnet build Dataphor.slnx` - 0 errors, warning count unchanged. Then, targeted:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ErrorSourceWindowTest|FullyQualifiedName~CompileErrorSourceClientTest|FullyQualifiedName~DataphorFaultChainTest|FullyQualifiedName~ErrorLocationTest|FullyQualifiedName~ErrorValueClientTest|FullyQualifiedName~ConnectionExceptionMessageTest|FullyQualifiedName~ContractParityTest|Name=ErrorSource|Name=ErrorLocations|Name=LibraryAdministration|Name=LibraryUpgrades"
```

44 passed, 0 failed, 31 s. (`Name=DiagnosticsLogic` was in an earlier run of the same filter and matched nothing - it is a fragment of `TestFramework.Coverage.Base`, not a coverage script.) No pre-existing failures surfaced; `tickets/.pre-existing-error.md` was not written.

## For the reviewer

### Verified by inspection, as the ticket asked

- **The `DataphorException(Exception)` wrap does not double-append.** `DataphorException(Exception)` and `DataphorException(Exception, Exception)` copy `GetDetails()` into their own `_details` field, so a wrapped context-carrying exception flattens the source into `Details` and the copy carries no `Context` of its own. `ExceptionToFault` copies the `Details` *field* rather than `GetDetails()`, so nothing appends twice. Not "fixed", as instructed; stated in the last paragraph of the new architecture page.
- **No nested compile can attach the wrong script.** `SetContext` fills every context-less `IContextException` in `plan.Messages`, so an outer message with no context could in principle be given an inner compile's script. Every run-time `Compiler.Compile(plan, …)` call site was checked - `DDLNodes.cs` and `ValueManager.cs` use `Program.Plan`, which is a **fresh** `Plan` created on demand; `CatalogDeviceSession.ClearCachedCatalogObjects` and `ApplicationTransaction` each construct a new `Plan` too - so none shares a message list with a compile that has already produced messages. The one case of pre-existing messages, `plan.Messages.AddRange(parserMessages)` in `ServerProcess.CompileStatement`, holds `SyntaxException`s, which are not `IContextException` and are skipped. No start-index parameter was added to `SetContext` for that reason; if a future call site compiles twice on one plan, it will need one.

### Gaps and things parked

- **`docs/migration-notes/d4-language.md` is at 3,992 words of the 4,000 cap - 8 words of room.** The next entry on that page, which the sibling ticket `feat-errors-carry-the-source-they-came-from` almost certainly owes, cannot fit at any honest length and has to split the page first, by the method in `tools/docs-migration-notes/README.md`. Not split here: this ticket's entry fits, and the project's precedent is that the ticket which cannot fit does the split. Recorded here rather than as a ticket because it is conditional on the next entry's size.
- **The 3.x reference pages for `System.Diagnostics.GetDetailedErrorDescription` and `GetErrorDescription` publish a sample output containing the old wording** *Exception occurred while executing the following code:* (`docs/reference/system-library/operators/`). They were left alone: that whole block is already stale in several other ways - it shows `C:\src\Alphora\…` file paths, `DataVar[]` signatures and a pre-3.x description format that `ExceptionUtility` has not produced for years - so editing one line of it would make it look current while it is not. Nothing asserts on it (`ReferenceSignatureGoldenTest` compares the declaration block only). A reviewer who wants the examples regenerated should file that as its own ticket for both pages.
- **`docs/migrating-to-4.0.md`'s `nothing literal` figures were re-measured** (thirty-three hits on sixteen pages → thirty-five on seventeen; twenty-seven whole-form cells → twenty-eight) **and its page lists corrected.** Only two of those numbers moved because of this ticket; the page list had already drifted when `devices-and-connections.md` was split into `when-a-device-statement-fails.md` and when `the-host-executables.md` gained such an entry. The notes index's *How to maintain it* makes keeping that list current the job of whoever adds such an entry, which is why it was done here rather than filed.
- **A parse error still carries no source.** `SyntaxException` is not an `IContextException`; parked as `feat-a-parse-error-carries-the-text-it-was-parsing` by the plan, and named in the new architecture page's last paragraph.
- **The run-time half is not covered end to end here.** `RuntimeException.GetDetails` changed in this ticket - it appends where it used to replace - and `AppendContext`'s branches are unit-tested, but no D4 or client test drives a run-time error's own `Context` through to a dialog. That is the sibling ticket's work, and it is the reason the migration note describes both halves.
- **Nothing measures the cost.** The claim that the success path is unaffected rests on reading the two fill points (both on an error path) rather than on a measurement; `PerfBaselineTest` was not run.

### Suggested review set, one ring wider

The implement set above plus the other `Compiling`/`Contracts` neighbours a regression would show up in: `FullyQualifiedName~CompiledScalarExpressionTest|FullyQualifiedName~HeldPlanStalenessTest|FullyQualifiedName~DebuggerSessionTest` and the coverage scripts `Name=DynamicEvaluation|Name=TableIndexer|Name=Exceptions|Name=DebugLibrary`. The change does not touch the lexer, the parser or the build, so the seven part commands should not be needed.
