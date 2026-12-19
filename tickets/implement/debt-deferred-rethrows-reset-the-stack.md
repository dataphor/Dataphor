description: Several places in the engine and client remember an error, finish some other work, and then throw that error again in a way that erases where it first happened, so the diagnostic stack shown for it points at the rethrow instead of the fault. Make each one keep the original stack, and make the compiler refuse the common form of the mistake from now on.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: Directory.Build.props, src/windows/ConfigurationUtility/DAE.Service.ConfigurationUtility.csproj, src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj, src/windows/Dataphoria/Dataphoria.csproj, src/engine/Base/BaseList.cs, src/engine/Base/DisposableList.cs, src/engine/Base/ExceptionUtility.cs, src/engine/DAE/Schema/Device.cs, src/engine/DAE/Device.Memory/MemoryDevice.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, src/engine/DAE/Connection/SQLConnection.cs, src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Language.D4/Parser.cs, src/engine/DAE/Runtime.Instructions/PlanNode.cs, src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/DAE/Server/ServerScript.cs, src/engine/DAE/Language/Lexer.cs, src/engine/Server/Schema/LibraryUtility.cs, src/protocol/Client/Server/LocalServer.cs, src/client/DAE.Client/DataSet.cs, src/client/DAE.Client/DAEDataSet.cs, src/client/DAE.Client/DataphorConnectionFactory.cs, tests/DAE.Server.Tests/ErrorStackTraceTest.cs, tests/Common.Tests/CleanupFailureTest.cs, docs/architecture/how-an-error-is-reported.md, docs/migration-notes/extensions-platform.md
----
Follows `debt-engine-api-calls-reset-the-stack-of-the-error-they-pass-on` (complete), which made the engine's two pass-on seams - the `WrapException` methods and `PlanNode.Execute` - keep an error's stack. The rule that ticket wrote into `docs/architecture/how-an-error-is-reported.md` (paragraph starting "The server context is only useful if it starts at the fault") is the rule here: **an exception passed on unchanged keeps the stack it was thrown with** - by a bare `throw;` inside a `catch`, by `ExceptionDispatchInfo.Throw` (or a helper over it) outside one. Same object, same error code, same message, same order of cleanup steps. The only behaviour change besides the stack is the "which failure is reported" change for the loops below, which is the rule `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md` already states for "a run of several cleanup steps" (that page names these very loops as the defect).

## The sites (re-measured 2026-12-18)

Command: `grep -rnE "throw [A-Za-z_][A-Za-z0-9_.]*;|throw \(Exception\)" src libraries --include=*.cs`, then each hit read. `dotnet build src/engine/DAE/DAE.csproj --no-incremental` reports CA2200 at exactly the six DAE catch-block sites below, which confirms the analyzer is live in this build.

### A. Catch-block rethrows of the caught variable (CA2200) - fix: bare `throw;`

| Site | Note |
|---|---|
| `src/engine/DAE/Compiling/Compiler.cs` ~6423, ~6489, ~13544 | the `NonFatalErrors` branch. Delete the multi-line `NOTE:` at ~6422 that lists the nine CA2200 sites - this ticket is its revisit; nothing replaces it |
| `src/engine/DAE/Language.D4/Parser.cs` ~86, ~396 | |
| `src/engine/DAE/Runtime.Instructions/PlanNode.cs` ~717 | the `ControlError` branch: `if ((toThrow == null) && (exception is ControlError)) throw;` |
| `src/engine/Server/Schema/LibraryUtility.cs` ~738 | `catch (Exception registerException) { loadedLibrary.DetachLibrary(); throw; }` - if `DetachLibrary` throws, that still replaces it, exactly as today; not this ticket's concern |
| `src/protocol/Client/Server/LocalServer.cs` ~304 | logs, then `throw;` |
| `src/client/DAE.Client/DAEDataSet.cs` ~825 | reports to `ErrorsOccurred`, then `throw;` |
| `src/client/DAE.Client/DataphorConnectionFactory.cs` ~97 | listed in the plan ticket as a deferred loop, but the `throw E;` is inside the `catch`: it is the last server's failure once every server has been tried. `throw;` keeps that choice (last server's error) and its stack. No `CleanupErrors` here - the earlier servers' failures are not cleanup failures and the method never reported them |

`Server/ServerTransaction.cs`, which the old `NOTE:` also named, has no such rethrow any more (it uses `CleanupErrors` since `the-engine-keeps-the-first-error-when-its-own-cleanup-fails`).

### B. Deferred loops outside any `catch` - fix: `CleanupErrors`

Each runs every step, remembers a failure, and throws it after the loop with `throw exception;`. Convert each to a `CleanupErrors errors = new CleanupErrors();` with `errors.Add(E)` in the existing per-step `catch` (keep every existing `LogError(E)` call where it is) and `errors.ThrowIfAny();` in place of the final throw. Keep the loop shape otherwise - do not restructure into `errors.Run(...)` lambdas where the existing `try`/`catch` has other statements in it.

| Site | Kept before | Reports now |
|---|---|---|
| `src/engine/Base/BaseList.cs` ~540, `DisposableList.Dispose(bool)` (non-generic, `List`-based) | the **last** item whose disposal failed | the first, later ones attached |
| `src/engine/Base/DisposableList.cs` ~88, `DisposableList<T>.Dispose(bool)` | last | first, later attached |
| `src/engine/DAE/Schema/Device.cs` ~1867, `InternalRollbackTransaction(DeviceTransaction)` (undo replay of a device transaction's operations, last to first) | last failure to happen | first to happen, later attached |
| `src/engine/DAE/Device.Memory/MemoryDevice.cs` ~548, `AfterCatalogRollback` (reconcile each altered table) | last | first, later attached |
| `src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs` ~445, `RollbackApplicationTransaction` (undo operations, last to first) | last | first, later attached. The throw sits inside a `try`/`finally { Monitor.Exit }`, which is fine for `ThrowIfAny` |
| `src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs` ~2364 (two loops in one method: dispose operations, then roll back each local transaction) | last across both loops | first across both loops, later attached. One `CleanupErrors` for the whole method, declared where `exception` is declared now |
| `src/client/DAE.Client/DataSet.cs` ~1797 `DoDataChanged`, ~1870 `StateChanged` (notify each data link) | the **first** failure; later ones dropped | the first, unchanged; later ones are now attached instead of dropped |

Disposal loops cannot spin on a failing item: `ValidatingBaseList<T>.RemoveAt` removes the item in a `finally` around `Removing`, so a throwing `Dispose` still shrinks the list (checked).

### C. A pass-on method called from catch blocks - fix: `ExceptionDispatchInfo.Throw`

`src/engine/DAE/Connection/SQLConnection.cs` ~246, `WrapException(exception, statement, mustThrow)`: when `InternalWrapException` returns null and `mustThrow` is set, it ends `throw exception;` on the caught exception its caller passed in. Dormant in this tree (every `InternalWrapException` override returns non-null), reachable from a custom connection class that returns null. Replace with `ExceptionDispatchInfo.Throw(exception);` (`System.Runtime.ExceptionServices`), the same form `Device.WrapException` uses through `ExceptionUtility.RethrowIfUnchanged`. Callers that pass `mustThrow: true` already follow it with `throw;`, which stays unreachable as before.

### D. D4's `raise` - fix: keep the stack when re-raising the handler's own error

`RaiseNode.InternalExecute` (`src/engine/DAE/Runtime.Instructions/ImperativeNodes.cs` ~596) ends `throw (Exception)program.Stack.ErrorVar;`. How the error variable works (read in `TryExceptNode` and `ErrorHandlerNode` just below it): `raise <expr>` stores the value in `program.Stack.ErrorVar` and throws it; `TryExceptNode` sets `ErrorVar` to the caught exception if it is not already set, runs the matching handler, then sets `ErrorVar` back to null. A bare `raise;` throws whatever `ErrorVar` holds - inside a handler, the error the handler caught, already thrown once. A handler variable (`on E : Error do`) holds the same object: `DataValue.CopyValue` returns an exception as it is.

**Decided rule:** a raise that re-raises the error the enclosing handler caught keeps that error's stack; a raise of any other value starts the stack at the raise. Concretely:

```csharp
object error;
bool isReraise;
if (NodeCount > 0)
{
	error = Nodes[0].Execute(program);
	// Re-raising the error the enclosing handler caught (on E : Error do raise E;) is passing it on unchanged.
	isReraise = (error != null) && Object.ReferenceEquals(error, program.Stack.ErrorVar);
	program.Stack.ErrorVar = error;
}
else
{
	error = program.Stack.ErrorVar;
	isReraise = true;
}
if (error == null)
	throw new RuntimeException(RuntimeException.Codes.NilEncountered);
program.ReportThrow();
if (isReraise)
	ExceptionDispatchInfo.Throw((Exception)error);
throw (Exception)error;
```

Preserve the existing order: `ErrorVar` is assigned before the nil check (it is assigned even when the value is nil, as today), then `ReportThrow`, then the throw.

**Why not `ExceptionDispatchInfo.Throw` on every raise** (the declined alternative; record it as an accepted-tradeoff `NOTE:` on the plain `throw` line): an `ExceptionDispatchInfo` rethrow adds the current frames to the exception's saved trace, and only a plain `throw` resets it. An error value kept in a D4 variable and raised again and again - a retry loop with `try raise E; except ... end` - would never see a plain `throw` again and its saved trace would grow on every raise. Under the decided rule that cannot happen: after each handled error `TryExceptNode` clears `ErrorVar`, so a later raise of the stored value is not a re-raise and is a plain `throw`, which resets the trace. The growth with repeated `ExceptionDispatchInfo` rethrows is the documented behaviour of that API and was not measured here; the rule does not depend on how fast it grows. `raise Error(...)` (a new value, never thrown) is unaffected either way - `ErrorVar` does not hold it - and the in-tree D4 has five bare `raise;` and no `raise <variable>;` (grep of `.d4` under `src libraries samples tests`), so the `raise E` arm is for applications.

### E. Stored errors rethrown on demand - deliberately left as plain `throw`

Not rethrows of an error in flight but errors kept on an object and thrown each time a caller asks: `Plan.CheckCompiled` (`src/engine/DAE/Compiling/Plan.cs` ~115, `throw _messages.FirstError;`), `ServerScript.CheckParsed` (`src/engine/DAE/Server/ServerScript.cs` ~106), and the lexer's error token (`src/engine/DAE/Language/Lexer.cs` ~126, ~223, ~233, ~245, `throw Error;` / `throw token.Error;`, stored at ~183). Each may be thrown many times, for the growth reason above, and the useful stack for "this plan did not compile" is the caller asking. Leave them; add one accepted-tradeoff `NOTE:` at `Plan.CheckCompiled`, `ServerScript.CheckParsed` and the lexer's store at ~183, e.g. `// NOTE: accepted tradeoff - a stored error is thrown with a plain throw, restarting its stack here, because it can be thrown many times and an ExceptionDispatchInfo rethrow would add to its saved trace each time; revisit if a report needs the stack it was first raised with (capture an ExceptionDispatchInfo when it is stored and throw that).`

Also out of scope, as the plan ticket said: sites that throw a *new* exception held in a variable (`LocalPlan.cs`, `LocalProcess.cs`, `SQLConnection.cs`'s `localException`), and `PlanNode.Execute`'s `throw toThrow;` (a replacement, or already guarded by the identity check the seam ticket added).

### F. The class-level guard - CA2200 as an error

In `Directory.Build.props`, beside the existing `TreatWarningsAsErrors`/`NoWarn` block (~line 155), add `<WarningsAsErrors>$(WarningsAsErrors);CA2200</WarningsAsErrors>` with a one-line comment: rethrowing a caught exception by name restarts its stack (see `docs/architecture/how-an-error-is-reported.md`); use `throw;`, or `ExceptionDispatchInfo.Throw` outside a `catch`. Append to `$(WarningsAsErrors)` rather than setting it outright, for the reason the `NoWarn` comment above it gives about outright settings. **Three projects set it outright today and would silently drop CA2200**: `src/windows/ConfigurationUtility/DAE.Service.ConfigurationUtility.csproj`, `src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj` and `src/windows/Dataphoria/Dataphoria.csproj` each have `<WarningsAsErrors>WFDEV006</WarningsAsErrors>`; change each to `$(WarningsAsErrors);WFDEV006` (keep the project files' formatting), and say in the props comment that a project must append, as with `NoWarn`. Check the guard reaches them with `dotnet msbuild <project> -getProperty:WarningsAsErrors`. A full `dotnet build Dataphor.slnx` with zero CA2200 errors is then the proof that section A is complete across every project, including any site the grep missed. It does not see sections B-E (no `catch` around the throw); those are by inspection.

## Documentation

- `docs/architecture/how-an-error-is-reported.md` (1,066 words; cap 1,500): extend the paragraph on keeping the stack by two or three sentences - CA2200 is a build error; a loop that runs several steps collects with `CleanupErrors`, whose `ThrowIfAny` keeps the first failure's stack; D4's bare `raise;`, and `raise E` of the error the handler caught, keep its stack while a raise of any other value starts at the raise; an error stored and thrown on demand (`Plan.CheckCompiled`, the lexer's error token) is thrown with a plain `throw` on purpose. Run `python tools/docs-size-check/check_size.py`.
- `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md` is at 1,445 of 1,500 words: do not add to it. Its "The defect" paragraph describes the loops in the past tense already ("remember only the last failure and rethrow it"); leave it.
- **Migration note**, `docs/migration-notes/extensions-platform.md`, one entry beside the existing `CleanupErrors` entry: when disposing a `DisposableList` (either the non-generic one or `DisposableList<T>`, assembly `Alphora.Dataphor`) fails for several items, the error raised is now the **first** item's, with each later failure attached (`ExceptionUtility.GetCleanupFailures`), where it used to be the last item's; the same first-failure rule now applies inside the engine when undoing a device transaction, an application transaction or a memory device's table alterations fails at more than one step, and in the client `DataSet`'s link notifications (whose first failure was already the one raised; later ones were dropped and are now attached). Every rethrown error now keeps the stack it was first thrown with, so a logged or displayed trace starts at the fault. `Look for`: `DisposableList`, `GetCleanupFailures`, `StackTrace`. Action: nothing, unless code compared which of several disposal failures arrived. Run `python tools/docs-migration-notes/check_notes.py`.

## Edge cases & interactions

- **A failure list of one** (the common case): `CleanupErrors` with one recorded failure throws that same object with its stack - identical to today except the stack. By inspection.
- **First-versus-last change** (BaseList, DisposableList, Device, MemoryDevice, both ApplicationTransaction loops): only visible when two or more steps fail in one call. Pinned for the disposal lists by the Common.Tests case below; the engine loops by inspection (no fixture can make two undo steps fail on demand without a test device, which is not worth adding for this).
- **The same exception recorded twice** in one `CleanupErrors` (a step rethrowing a stored error that an earlier step also threw): `AttachCleanupFailure` already refuses to attach an exception to itself. By inspection.
- **Logging unchanged**: each engine loop still calls `Server.LogError(E)` for every failure, in the same place; the reported error now also carries attachments, which `Engine.LogError` prints, so a failure that is logged again further up appears with its attachments. The parent page already describes that double appearance as accepted.
- **`raise;` outside any handler** with `ErrorVar` null: still `NilEncountered`, unchanged.
- **`raise E` where `E` is the handler's variable, after an inner `try ... except` inside the same handler has run**: the inner `TryExceptNode` cleared `ErrorVar`, so this raise is not recognised as a re-raise and starts its stack at the raise - the pre-existing behaviour, and the reason the growth case cannot occur. (A bare `raise;` there already fails with `NilEncountered` today, because `ErrorVar` is null; pre-existing, not this ticket's.) By inspection.
- **A debugger break on raise**: `program.ReportThrow()` runs before either throw form, unchanged.
- **Stored-error sites (section E)** keep plain `throw`; the `NOTE:`s say why.
- **Remote clients**: what crosses the wire is unchanged (`bug-a-remote-client-shows-its-own-stack-as-the-server-context` in backlog owns the server-context field); in-process callers, the server log and `GetDetailedErrorDescription` gain the kept frames.
- **CA2200 in projects not otherwise touched** (libraries, Windows projects): the full build shows any; fix each with `throw;` in this ticket if one appears.

## Tests

- **Reproduction for section D**, `tests/DAE.Server.Tests/ErrorStackTraceTest.cs`, one new test with two `[TestCase]`s, the scripts `try raise Error('boom'); except raise; end;` and `try raise Error('boom'); except on E : Error do raise E; end;`: catch the `DataphorException` from `Process.Execute` and assert that its `StackTrace` contains `RaiseNode.InternalExecute` **twice** - the frame of the original raise (kept) and the frame of the re-raise. Today the re-raise restarts the trace and it holds that frame once; run the cases against the unchanged `RaiseNode` first and record that they fail that way.
- **Reproduction for section B**, `tests/Common.Tests` (beside `CleanupFailureTest.cs`, which holds the `CleanupErrors` cases; a new fixture file or a case in that one, the implementer's choice), one test with two cases, the non-generic `DisposableList` and `DisposableList<T>`: a list of three items, the first and third of which throw from `Dispose` with distinguishable messages (an item class declared in the test). Disposing the list raises the first item's exception, `ExceptionUtility.GetCleanupFailures` on it returns the third's, the middle item was disposed, the list is empty, and the raised exception's `StackTrace` contains the throwing item's `Dispose` frame. Today it raises the third item's exception with its stack starting in `DisposableList.Dispose`.
- No test for sections A, C, E or F: A and F are enforced by the compiler, C is dormant in this tree, E is unchanged.

Targeted runs (implement stage): after `dotnet build Dataphor.slnx`,
`dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ErrorStackTraceTest|Name=LanguageConstructs|Name=Exceptions|Name=ErrorLocations|Name=ErrorSource|Name=ApplicationTransactions|Name=Transaction.RolledBackDrop"` and
`dotnet test tests/Common.Tests --no-build --filter "FullyQualifiedName~CleanupFailureTest|FullyQualifiedName~<the new fixture>"`. Review widens to the other `Transaction.*` scripts and the `DAE.Client` fixtures.

## TODO

- Section F first: add `CA2200` to `WarningsAsErrors` in `Directory.Build.props`, build, and confirm the errors are exactly the section A list (fix any extra one the same way).
- Section A: bare `throw;` at each site; delete the CA2200 `NOTE:` in `Compiler.cs`.
- Section B: convert the seven loops to `CleanupErrors`, keeping each `LogError`.
- Section C: `ExceptionDispatchInfo.Throw(exception)` in `SQLConnection.WrapException`.
- Section D: write the two `ErrorStackTraceTest` cases, see them fail, then change `RaiseNode.InternalExecute` as above with the accepted-tradeoff `NOTE:` on the plain throw.
- Section B test in `tests/Common.Tests`: see it fail before the `BaseList.cs`/`DisposableList.cs` change if the order of work allows.
- Section E: the three `NOTE:`s.
- Docs: the parent-page sentences, the migration note, `check_size.py` and `check_notes.py`.
- Preserve each file's tabs, CRLF and byte-order mark (`DisposableList.cs` and `ErrorStackTraceTest.cs` have one).
- Build the whole solution, run the targeted filters above, and name them in the handoff.
