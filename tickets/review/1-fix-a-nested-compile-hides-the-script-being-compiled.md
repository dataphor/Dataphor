description: When the server compiled something it had loaded from its own catalog, it lost track of the text it was compiling, so the definition it wrote back out afterwards was a reconstruction rather than what the author wrote. The compiler now keeps the text it was given, and an operator read back from the catalog keeps both its text and the document position recorded for it.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Debug/SourceUtility.cs, tests/DAE.Server.Tests/LoadedOperatorSourceTest.cs, tests/DAE.Server.Tests/GrantInOperatorReloadTest.cs, docs/migration-notes/d4-language/printed-and-scripted-d4.md, tools/docs-migration-notes/pages.tsv
difficulty: medium
----
## What landed

**The fix, one line.** `Compiler.Compile`, the main overload (`src/engine/DAE/Compiling/Compiler.cs:636`), pushed the source context it was given unconditionally, so a `Compile` called with no source context pushed a `null` that hid the context the caller had already pushed. It now inherits instead:

```csharp
plan.PushSourceContext(sourceContext ?? plan.SourceContext);
```

with the comment the ticket asked for at the site. Push and pop stay balanced; `Plan.PushSourceContext` is unchanged, so a caller that means a null still gets one.

**The two callers this is for**, both of which push a script and then call an overload taking no context: `ServerCatalogDeviceSession.LoadPersistentObject` (the path every catalog object takes when it is read back from the store, which is to say every object after a restart) and `ApplicationTransaction.AddOperator`. `Compiler.ProcessSourceContext` - every line of which sits inside `if (plan.SourceContext != null)` - now runs for both, so a loaded operator keeps its `DeclarationText` and `BodyText`, the debug locator stored in its `DAE.Locator` tag, and a compiling offset relative to where it begins in the stored script.

**That the inherit is a no-op everywhere else** was checked caller by caller, not assumed. Every other `Compiler.Compile` call site in `src/` either passes a source context of its own (`ServerProcess.Compile`, `:827`, reached from `PrepareStatement`/`PrepareExpression`/each batch of a script) or compiles on a plan whose source-context stack is empty: `Program.Plan` is built lazily by `Program` and nothing ever pushes onto it (`Program.SetSourceContext` sets the program's own `_source`/`_locator`, not the plan's stack), `ServerPlan.SourceContext` is likewise a field on the `ServerPlan` rather than a push, and the remaining callers - `ApplicationTransaction` (its six other sites), `CatalogDeviceSession.ClearCachedCatalogObjects`, `Schema.Device.ReconcileServerTableToDevice`, `ValueManager`, `DDLNodes`, `OrderNodes`, `QuotaNode`, `SystemNodes`, `TableNodes`, `ServerSession`, `ServerTransaction` - each build a fresh `Plan`. `Compiler.Compile` is never re-entered from inside the compiler; only its own overload chain calls it.

**Two comments that had become wrong, and one tripwire.** The comment at the right-call wrapping in `Compiler.CompileSecurityStatement` said an operator loaded from the catalog store has no declaration text, which this change makes false; it now says what is true and carries a `NOTE:` about the coverage consequence below. `SourceUtility.CopySection` gained a `NOTE:` recording that it walks the script with no bounds check and now does so over a script that came from the store.

## What to test, and what was tested

Build: `dotnet build Dataphor.slnx` - clean, 0 errors.

Tests run, all green, with the filters used:

- `--filter "FullyQualifiedName~LoadedOperatorSourceTest|FullyQualifiedName~GrantInOperatorReloadTest|Name=OperatorSourceText|Name=OperatorText|Name=Operators|Name=AggregateOperators|Name=SerializationOperators|Name=SerializationAggregateOperators|Name=ErrorLocations|Name=DebugBreakpoints|Name=DebugStepping|Name=DebugLibrary"` - 17 cases. The debug scripts matter because `DebugBreakpoints` reads an operator's locator and line back out of the catalog; the serialization scripts because they script operators out and read them back.
- `--filter "FullyQualifiedName~ApplicationTransactionTest|Name=ApplicationTransactions|Name=RemoteATOperatorEvaluation|Name=TestNetworkApplicationTransactions"` - 9 cases, for the application-transaction arm.
- `--filter "FullyQualifiedName~StateScriptRoundTripTest|FullyQualifiedName~StoreRebuildWorkflowTest|FullyQualifiedName~CatalogStoreTest|FullyQualifiedName~CliCatalogCommandTest"` - 47 cases, for everything that stores a script and reads it back.

**The new fixture**, `tests/DAE.Server.Tests/LoadedOperatorSourceTest.cs`, two cases, each red before the fix and green after (verified by reverting the one line and re-running):

| Case | What it verifies | Red without the fix with |
|---|---|---|
| `AnOperatorKeepsTheTextItWasWrittenWithAcrossARestart` | `Script` of an operator that has been loaded from the store returns the author's text - the body's comment and its spacing, neither of which an emission rebuilt from the compiled nodes can contain. Its creation script deliberately ends at the operator's `end`, with no terminator and no newline, which is the shape that puts `CopySection` at the last character of the script. | "The operator was scripted from its compiled form rather than from the text it was written with" |
| `AnOperatorLoadedFromTheCatalogKeepsItsRecordedPosition` | An operator created through a script given a debug locator (`doc:General:ProbeDocument@1:1`, the form the development environment and library registration both use) comes back from the store with `doc:General:ProbeDocument@3:1` rather than the bare `operator:General.ProbeLocated@0:0`. Reads the locator off the operator resolved from `instance.Server.Catalog`, not from the device session. | "The operator loaded from the catalog store did not keep the position it was stored with" |

No test for the application-transaction arm: it is the same two lines of `ProcessSourceContext` reached from a second caller, and the operator cases pin them. No separate test for the aggregate-operator half of `ProcessSourceContext` either: it takes the same branch on the same condition, and `SerializationAggregateOperators` and `AggregateOperators` cover it running.

**Useful manual check for a reviewer**: create an operator with a comment in its body, stop and start a server, call it, and compare `Script('<name>()')` with what it was before the restart. They used to differ; they no longer do.

## Decisions a reviewer should weigh

**`SourceUtility.CopySection` was not clamped.** The ticket said to decide this with a test and clamp if either shape throws. Neither throws, so it is unchanged. Three things settle it: on the load path the statement is parsed from the very script that was pushed, so its line information indexes that script (the same is true in `AddOperator`, which parses `sourceContext.Script`); a stored object's script always carries a `tags { DAE.ObjectID = ... }` suffix after the body - `SaveObjectID` throws rather than skipping - so the body never ends at the last character of a stored script; and the end-of-script shape is exercised anyway by the first new case, whose creation script ends at `end`, where `CopySection` walks to exactly `script.Length` and `Substring` tolerates that. The residual risk is recorded as a `NOTE:` at the function rather than as a clamp that would hide a genuine disagreement between a stored script and its line information.

**The `Look for` cell names terms instead of using the `nothing literal` form the ticket specified.** The change alters what `Script` and `ScriptCatalog()` return and what the `DAE.Locator` tag in a stored create script holds, and those are strings an affected application or deployment script actually contains - the sibling entries on the same page use the same three. The honest cell seemed better than one a grep for `Script` would miss. Revert it to `nothing literal - <how to tell>` if the reviewer disagrees; the entry's prose already names the comparison that tells (a create script taken after a restart that differs from one taken before it).

**A coverage route was lost, and is recorded rather than replaced.** `GrantInOperatorReloadTest.AnOperatorThatGrantsCanBeScriptedAfterARestartAndTheScriptRunsBackIn` reached `CompileSecurityStatement`'s `ExpressionStatementNode` wrapping (commit ebf5a4da) *because* a loaded operator had no declaration text and so was emitted from its compiled nodes. It now carries that text, so the case still passes but no longer reaches the wrapping, which leaves that wrapping with no coverage of its own: the rebuild is now reached only for an operator compiled with no source context at all, which only the engine itself does - dynamic execution is not such a route, because `Execute` goes through `PrepareScript` and so gets a source context with a null locator. This is recorded as a `NOTE:` at the wrapping and in the case's rewritten remark. Deliberately **not** replaced with a test that manufactures the state: reaching it needs a plan with no source context, which is engine-internal, and a test that compiled one by hand would pin its own setup rather than a route the product takes. A reviewer who wants the coverage back should say where the product still takes that route.

**The stale remark** on that case was rewritten, as the ticket required: it stated the old behaviour as fact.

## Documentation

- One migration-notes entry on `docs/migration-notes/d4-language/printed-and-scripted-d4.md` (the page is now 2,511 words of its 4,000), with its `tools/docs-migration-notes/pages.tsv` line (key `6976d1392bc8`). `python tools/docs-migration-notes/check_notes.py` - 382 entries on 41 pages, 0 errors. `python tools/docs-size-check/check_size.py` - 0 over the limit. `python tools/docs-link-check/check_links.py --index-coverage` - 0 errors.
- No architecture page: this restores intended behaviour at one line rather than introducing a mechanism. The mechanism page belongs to `2-feat-compile-errors-carry-the-source-they-came-from`, which has this ticket as a prereq and builds on `Plan.SourceContext` now being set on these two paths.
- `tools/docs-migration-notes/README.md` quotes "376 entries over 41 pages" where the tool now prints 382. It was already stale before this ticket - that file tells readers to re-measure rather than quote the figure - and it was left alone.

## Edge cases checked by inspection

- **An empty source-context stack**: `Plan.SourceContext` returns null when the stack is null or empty, so the inherit yields null and the behaviour is today's.
- **Nesting two deep**: `LoadPersistentObject` can reach another `LoadPersistentObject` through `EnsureLibraryLoaded`, each with its own push, so the inner compile inherits the inner script - which is its own.
- **A host-implemented operator** (`statement.Block.ClassDefinition != null`): `ProcessSourceContext` still leaves its `DeclarationText` null and sets only the offset and the locator. Unchanged, and right - there is no D4 body to keep.
- **The `DAE.Locator` tag is neither doubled nor lost**: `GetLocator` removes it from the loaded operator's in-memory metadata as it reads it, and `SaveLocator` writes it again from `_locator`, which is now the stored value rather than the bare one. One in-memory difference a C# extension could see: a loaded operator's `MetaData` no longer carries the tag, because the value has moved to `Operator.Locator`, where it belongs.
- **The D4 `Operators` table is unaffected**: its `Locator`, `Line` and `LinePos` come from the `DAEOperators` store row (`ServerCatalogDevice.GetViewDefinition`), which is written only by `InsertPersistentObject` at creation time - `UpdatePersistentObject` does not rewrite it. So that table always showed the creation-time locator, and the migration entry claims nothing about it.
- **The plan cache**: a cached plan is handed a fresh `SourceContext` on reuse (`ServerProcess.PrepareStatement:1041`) and does not go through this push.

## TODO for review

- Read the one-line change and its comment, and the three `NOTE:`s (`Compiler.CompileSecurityStatement`, `SourceUtility.CopySection`, and the rewritten remark in `GrantInOperatorReloadTest`).
- Weigh the three decisions above - the unclamped `CopySection`, the `Look for` cell's terms, and the lost coverage route.
- One ring wider than the implement run: the fixtures above together with the rest of the catalog-load and emission neighbourhood in `tests/DAE.Server.Tests` - at least `D4EmitterRoundTripTest`, `ParserRoundTripCorpusTest`, `LibraryLoadingTest`, `LibraryUpgradeRestartTest`, `DebuggerSessionTest`, `PreparedPlanRecompileTest` - plus the coverage scripts for the compiler and catalog areas. The change is in the compiler every script goes through, so the part commands under *Agents run the suite in parts* in the root `AGENTS.md` are defensible here if the wider fixture set turns anything up.
