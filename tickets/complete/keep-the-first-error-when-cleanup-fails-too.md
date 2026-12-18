description: Added a shared way to run work and then clean up after it: when both fail, the error that explains the failure is the one reported and the cleanup's error is shown beneath it instead of replacing it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/Base/ExceptionUtility.cs, src/hosts/Cli/Program.cs, tests/Common.Tests/CleanupFailureTest.cs, docs/architecture/how-an-error-is-reported.md, docs/architecture/how-an-error-is-reported/the-source-text.md, docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md, docs/README.md, docs/architecture.md, docs/migration-notes/extensions-platform.md, tools/docs-migration-notes/pages.tsv
----
First of three tickets split from `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it` (GitHub issue #104). This one adds the rule and the primitive; `the-engine-keeps-the-first-error-when-its-own-cleanup-fails` applies it inside the engine and `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it` applies it where a caller stops a process. Both are in `implement/` with this slug as a prereq. Nothing in the product calls the new helpers yet, so the only behaviour change this commit ships on its own is in the two error printers, and it shows only on an exception that carries an attachment, which nothing creates yet.

## What was built

**`src/engine/Base/ExceptionUtility.cs`** (assembly `Alphora.Dataphor`; tabs, CRLF and no byte-order mark kept):

- `ExceptionUtility.RunThenCleanup(Action, Action, Action<Exception> = null)` and `RunThenCleanup<T>(Func<T>, ...)`: `try { work } catch (Exception failure) { CleanupAfterFailure(...); throw; } cleanup();`. A catch and not a `finally`, so the in-flight exception is known and `throw;` keeps its stack.
- `CleanupAfterFailure(failure, cleanup, report = null)`: runs the cleanup; a failure of it is attached to `failure` and handed to `report`. Never throws. A cleanup that throws the very exception in flight is neither attached nor reported.
- `AttachCleanupFailure(failure, cleanupFailure)`: appends to a `List<Exception>` in `failure.Data` under the private key `"Alphora.Dataphor.CleanupFailures"`. Never throws: a null `failure`, a missing or read-only `Data`, a `Data` that throws, or a key holding something other than a `List<Exception>` all fall back to `Trace.WriteLine` of the cleanup failure's detailed description. Self-attachment is ignored. The accepted-tradeoff `NOTE:` about `DataphorException` copy constructors losing `Data` is at the top of its body.
- `GetCleanupFailures(exception)`: a snapshot array, oldest first; empty for null, no attachment, or a `Data` that throws. Never throws, because `DetailedDescription` calls it on error paths.
- A report callback that throws is caught and the cleanup failure goes to the trace instead (private `ReportCleanupFailure`, `TraceCleanupFailure`; the latter swallows a throwing trace listener).
- New public class `CleanupErrors` beside it: `Run(step)`, `Add(exception)` (first becomes `Exception`, later ones attached to it; null ignored), `Exception`, `ThrowIfAny()` through `ExceptionDispatchInfo.Throw`.
- `DetailedDescription`: after each level's text, each attached failure under `---- While cleaning up afterwards ----`, described in full by the same routine. A reference-identity `HashSet<Exception>` of everything already described (each level is added on entry, before its inner exceptions) stops cycles and stops an attachment that is also an outer level from being printed twice. It uses `System.Collections.Generic.ReferenceEqualityComparer` fully qualified, because Base has its own `Alphora.Dataphor.ReferenceEqualityComparer`, which hashes through an overridable `GetHashCode`. With no attachments the output is byte-for-byte what it was: an inner-exception chain cannot contain one object twice, so the set never skips anything there.
- `BriefDescription` and `AppendMessage`: unchanged.

**`src/hosts/Cli/Program.cs`**, `Failure.Describe`: after the "caused by" chain, one `  while cleaning up afterwards: <message>` line per attachment, read from every level of the chain and recursing into each attachment's own chain. A reference-identity set seeded with every level of the main chain is the cycle guard. Byte-order mark and CRLF kept; `using System.Collections.Generic;` added.

**Documentation.** `docs/architecture/how-an-error-is-reported.md` was at 1,491 of 1,500 words, so it is split. *The source text* section moved verbatim (by script, line-checked) to `how-an-error-is-reported/the-source-text.md`. One sentence changed in the move: "the two `catch (CompilerException)` blocks named above" now names `InternalCompileStatement`/`InternalCompileExpression` and links the parent's `#the-position`. The parent keeps a two-sentence pointer section and gains *When the cleanup fails too* linking the new `how-an-error-is-reported/when-cleanup-fails-too.md` (the rule, the rejected alternatives, the helper table, the never-throws fallbacks, that the attachment is in-process only, where it is shown, the cycle guard). Both children are indexed under the parent in `docs/README.md`; the parent's line there and in `docs/architecture.md` mention the new subject. Measured: parent 876, children 826 and about 1,010 words.

**Migration note.** One `done` entry on `docs/migration-notes/extensions-platform.md` after the `PathUtility` one, with the ticket's `nothing literal` Look-for text, and its `pages.tsv` line (key `872b33e29c7f`).

## Validation run

- `dotnet build Dataphor.slnx`: succeeded; no warning in the edited files.
- `dotnet test tests/Common.Tests --no-build --filter FullyQualifiedName~CleanupFailureTest`: 5 passed.
- `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RuntimeErrorSourceTest|FullyQualifiedName~CliD4CommandTest|FullyQualifiedName~CliCommandLineTest"`: 18 passed, exit code 0. These are the existing fixtures over `DetailedDescription` (`System.Diagnostics.GetDetailedErrorDescription` output) and over the CLI's error output, so they show the no-attachment output is unchanged.
- `python tools/docs-size-check/check_size.py`, the link check from `.github/workflows/docs.yml` (`check_links.py docs --installed-set installer/image/installed-docs.txt --index-coverage`), `python tools/docs-migration-notes/check_notes.py` (and its unit tests), `python tools/path-hygiene-check/check_paths.py`: all clean.

## Tests added (`tests/Common.Tests/CleanupFailureTest.cs`)

- `WhenBothFailTheWorksErrorPropagatesWithTheCleanupsAttached`: the same work exception object propagates, its `StackTrace` names the work's method (`FailTheWork`, kept out of line with `NoInlining`), `GetCleanupFailures` is exactly the cleanup's exception, and the report callback received it.
- `WhenOnlyTheCleanupFailsItsErrorPropagatesAsItIs`: the success-path branch every caller with no error in flight depends on. The cleanup's exception object propagates unwrapped, nothing is attached, nothing is reported.
- `WhenOnlyTheWorkFailsItsErrorPropagatesWithNothingAttached`: the work's exception propagates, the cleanup ran, nothing is attached.
- `ASequenceRunsEveryStepAndReportsTheFirstFailureWithTheLaterOnesAttached`: three `CleanupErrors` steps, the first and third throwing. All three ran, `ThrowIfAny` throws the first with its original stack, and the third is attached.
- `TheDetailedDescriptionShowsAttachmentsAndEndsOnACycle`: the exact heading-and-message layout after the level's text, exactly one heading for a two-exception cycle (A on B on A), and self-attachment recording nothing.

## Known gaps and things to look at

- **The migration-notes entry describes the finished state.** As the ticket asked, it says the engine's cleanup loops report their first failure rather than their last, and that an operation's error is now the one raised. Neither is true until the two dependent tickets land; each of them is told to confirm the entry's wording. If review prefers the record to be exact at every commit, split the behaviour sentence into a `planned` entry that the last dependent flips to `done`.
- **`Failure.Describe` is verified by inspection only**, as the ticket specified: it is `internal` and the repository has no `InternalsVisibleTo`. It prints only the message of each attachment, not the attachment's own inner chain.
- **The never-throws fallbacks are verified by inspection**, not by a test: read-only or overridden `Data`, a key holding a foreign value, a throwing report callback, a throwing trace listener. Thread safety also by inspection: there is no locking, and attachments are added on the catching thread. `GetCleanupFailures` returns a copy, so a reader never sees a list being appended to.
- `AttachCleanupFailure` does not de-duplicate: attaching the same exception twice records it twice. `DetailedDescription` and `Failure.Describe` print it once.
- Overload resolution: an expression-bodied lambda that yields a value (`() => x.Foo()` where `Foo` returns something) binds to the `Func<T>` overload. That is harmless, since the result is simply discarded, but the next tickets' authors should know it.

## Review findings

Read `ticket(implement): keep-the-first-error-when-cleanup-fails-too` before the handoff, then every file it touches and the callers of `ExceptionUtility.DetailedDescription` (`Engine.LogError`, `LibraryUtility`, `SystemNodes`, the two Windows forms, Dataphoria's exception form).

**Tests run** (after `dotnet build Dataphor.slnx`, 0 errors): `dotnet test tests/Common.Tests --no-build` - the whole project, 29 passed, since it is small and holds the new fixture. `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~RuntimeErrorSourceTest|FullyQualifiedName~DataphorFaultChainTest|FullyQualifiedName~.Cli|FullyQualifiedName~D4RunnerCommandLineTest|Name=ErrorSource|Name=Exceptions|Name=LibraryAdministration|Name=LibraryUpgrades|Name=TableIndexer"` - 109 passed, 1 skipped (`Exceptions`, a recorded known-failure owned by `test-pre-3-1-scripts-policy`). That set is every fixture over `DetailedDescription`, the fault chain and the command-line tool's error output, plus every coverage script that calls `System.Diagnostics.GetDetailedErrorDescription`, which is the D4-visible face of the printer this change altered. No part command: the change is in one utility class and one printer, not infrastructure. Docs gates: `check_size.py`, the link check with `--installed-set ... --index-coverage`, `check_notes.py` - all clean.

**Correctness, checked and found sound.**
- The three branches of `RunThenCleanup` and both overloads: the work's exception propagates by `throw;` with its stack; a cleanup-only failure propagates unwrapped; the success path runs cleanup once, outside the catch, so a cleanup failure is never caught by the helper's own catch.
- `CleanupAfterFailure`/`AttachCleanupFailure`/`GetCleanupFailures` never throw: every `Data` access is inside a try, the trace fallback swallows a throwing listener, and the report callback is guarded.
- Termination of both printers on cycles: every recursion through an attachment adds a new object to the reference-identity set first, and inner-exception chains are finite, so both end. One accepted imperfection: an attachment whose own inner chain contains an exception already described prints that inner exception again (inner chains are walked unconditionally); it terminates and the case is contrived, so it was left.
- `System.Collections.Generic.ReferenceEqualityComparer` is correctly fully qualified in both files: inside `Alphora.Dataphor.*` the unqualified name binds to Base's own comparer, which hashes through `GetHashCode`.
- No code anywhere in `src/` or `libraries/` enumerates or copies `Exception.Data`, so the `List<Exception>` value is seen by nothing but these helpers; the fault contract does not carry `Data`, as the doc says.
- With no attachment, `DetailedDescription` output is byte-for-byte unchanged (the loop is empty); the existing fixtures above confirm it.

**Found and fixed in this pass.** None in code.

**Tripwires recorded.**
- A site that passes the server log as the report callback and whose failure is later written to the same log by `Engine.LogError` would log the cleanup failure twice (once alone, once under the failure's heading). Parked as a sentence in `docs/architecture/how-an-error-is-reported/when-cleanup-fails-too.md` (*Where an attachment is kept*); it is for the two dependent tickets, which choose the callbacks.

**Considered and left.**
- The migration-notes entry describes the finished state (engine cleanup loops reporting their first failure, an operation's error being the one raised) before the two dependent tickets make it true. Both dependents (`the-engine-keeps-the-first-error-when-its-own-cleanup-fails`, `debt-a-failure-while-stopping-a-process-replaces-the-error-before-it`) are in `implement/` with this ticket as prereq and each is told to confirm that wording, so the gap lasts only until they land; splitting it into a `planned` entry would add a flip step for no reader's benefit.
- `catch`-then-rethrow differs from `finally` in one way the doc does not mention: an outer exception filter (`catch ... when`) now runs after the cleanup rather than before it. Nothing in the tree relies on filter ordering around cleanup, and the helpers have no callers yet; not recorded further.
- Reading `Exception.Data` allocates the dictionary on a `System.Exception` that had none; this happens only while an error is being described, so it costs nothing that matters.
- `Failure.Describe` and the never-throws fallbacks remain verified by inspection, as the implementer said; `Failure.Describe` is `internal` with no `InternalsVisibleTo`, and nothing in the product creates an attachment until the dependents land, at which point their own reproductions exercise the CLI path. No test added.

**Tests reviewed.** The five cases in `CleanupFailureTest` each pin a distinct branch of the rule the dependents rely on (both fail, cleanup only, work only, a sequence, the description layout and cycle); none restates the implementation or tests a mock. Kept all five; none added.

**Docs.** The split of `how-an-error-is-reported.md` was checked against the pre-split text: the moved section is intact on `the-source-text.md`, the parent's pointer section and the new *When the cleanup fails too* section link correctly, and both children are indexed in `docs/README.md`. Every claim on the new page about which displays use `DetailedDescription` was checked against its call sites.
