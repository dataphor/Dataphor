description: When the server compiles something it loaded from its own catalog, it loses track of the text it is compiling, so the definition it rebuilds afterwards is a reconstruction rather than what the author wrote. Make the compiler keep the text it was given.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/DAE/Compiling/Compiler.cs, src/engine/DAE/Compiling/Plan.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs, src/engine/DAE/Schema/Operator.cs, tests/DAE.Server.Tests/GrantInOperatorReloadTest.cs, docs/migration-notes/d4-language/printed-and-scripted-d4.md
difficulty: medium
----
## The one site

`Compiler.Compile`, the main overload, at `src/engine/DAE/Compiling/Compiler.cs:632`:

```csharp
plan.PushSourceContext(sourceContext);
```

The push is unconditional, and `Plan.SourceContext` (`src/engine/DAE/Compiling/Plan.cs:615`) is the top of that stack. So a `Compile` called with no source context pushes a `null` that **hides the source context the caller already pushed** for the whole of that compile. Exactly two callers do that - they push the script they are about to compile and then call an overload of `Compile` that takes no source context, which pushes `null` on top of it:

- `ServerCatalogDeviceSession.LoadPersistentObject` (`src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs:1485`) - the path every catalog object takes when it is loaded from the catalog store, which is to say every object after a server restart.
- `ApplicationTransaction.AddOperator` (`src/engine/DAE/Device.ApplicationTransaction/ApplicationTransaction.cs:1888`) - recompiling an operator into an application transaction.

There are only three `PushSourceContext` call sites in the tree (the two above and `Compile` itself), so this is the whole of it.

## What is lost

`Compiler.ProcessSourceContext` (`Compiler.cs:6724` for operators, `:7072` for aggregate operators) is the consumer. Everything it does sits inside `if (plan.SourceContext != null)`; the `else` branch does one thing, which is to give the operator a bare `operator:<name>@0:0` locator. So on both paths above:

- **`DeclarationText` and `BodyText` are never set.** The tree already records this as observed behaviour, in the remarks of `GrantInOperatorReloadTest.AnOperatorThatGrantsCanBeScriptedAfterARestartAndTheScriptRunsBackIn`: *"an operator loaded from the catalog store carries no declaration text, so Script and every other emission rebuild its body from the compiled nodes"*. `Schema.Operator.EmitStatement` (`src/engine/DAE/Schema/Operator.cs:671`) emits the stored text verbatim when `DeclarationText` is set and reconstructs the statement from the parse tree when it is not - so after a restart, `Script`, `ScriptCatalog` and the create script the catalog stores for an operator are all reconstructions, losing the author's comments, spelling and layout.
- **The stored debug locator is dropped.** `Schema.Operator.GetLocator` reads the `DAE.Locator` metadata tag, and `ProcessSourceContext` calls it only inside the branch that is never taken here - so a loaded operator's in-memory `Locator` becomes `operator:<name>@0:0` instead of the document position it was stored with. The tag itself survives in storage (`GetLocator` removes it from the metadata it reads, and `SaveLocator` writes it again from `_locator`, which is why the stored value is not corrupted, only ignored); it is the in-memory value that is wrong, and that value is what a run-time error inside the operator is placed against and what the debugger steps through.
- **`plan.CompilingOffset` is not set**, so the line numbers the operator's plan nodes carry are relative to the start of the stored script rather than offset to where the operator begins in it.

## The fix

Push the enclosing source context where the call gives none, so that a nested compile inherits the script its caller is compiling rather than blinding it:

```csharp
// A compile given no source context of its own inherits the enclosing one rather than hiding it: the two callers that
// push a script and then call an overload taking no context - loading an object from the catalog store, and recompiling
// an operator into an application transaction - are compiling exactly that script, and a null here left
// ProcessSourceContext with nothing to take the operator's text, its stored locator and its line offset from.
plan.PushSourceContext(sourceContext ?? plan.SourceContext);
```

Push and pop stay balanced, so nothing else about the stack changes. Keep the change in `Compile` rather than in `Plan.PushSourceContext`: the push is what has to decide, and a `PushSourceContext` that silently refuses a null would surprise a later caller that means it.

**Why the inherited context is the right one, not merely a nearer one.** In both callers the statement being compiled was parsed from the script that was pushed (`LoadPersistentObject` parses `script`; `AddOperator` parses `sourceContext.Script`), so the statement's line numbers index that script and `SourceUtility.CopySection` cuts the right text out of it. Everywhere else, `Compile` is reached either with a source context of its own (`ServerProcess.Compile`, so nothing changes) or on a plan whose source-context stack is empty - `Program.Plan` is created lazily and never has one pushed, and the remaining callers build a fresh `Plan`. So the inherit is a no-op outside the two sites named above. Say so in the handoff with the call sites you checked.

## Edge cases & interactions

- **A plan with an empty source-context stack.** `plan.SourceContext` returns null when the stack is null or empty, so `sourceContext ?? plan.SourceContext` is still null and the behaviour is today's. Verified by inspection of `Plan.SourceContext`.
- **Nesting two deep.** `LoadPersistentObject` can reach another `LoadPersistentObject` through `EnsureLibraryLoaded`, each with its own push; the inner compile inherits the inner script, which is its own. By inspection of the push/pop pairing.
- **The aggregate-operator path** (`ProcessSourceContext` at `Compiler.cs:7072`) takes the same branch on the same condition and gets the same four pieces - `DeclarationText`, `InitializationText`, `AggregationText`, `FinalizationText`. Cover it by inspection; do not add a second test for it unless the operator test does not exercise `SourceUtility.CopySection` over the same code.
- **An operator whose body is a class definition** (`statement.Block.ClassDefinition != null`, a host-implemented operator): `ProcessSourceContext` deliberately leaves `DeclarationText` null for those and only sets the offset and the locator. Keep that; a host-implemented operator has no D4 body to keep.
- **`SourceUtility.CopySection` throws on inconsistent line information** - it walks the script with `script[pos++]` and has no bounds check. It now runs on the catalog-load path, over text and line numbers that came from the store rather than from a client, and a throw there would fail the load of a catalog object. Decide this with a test over a stored operator whose body ends at the last character of the script (no trailing newline) and one that is a single line; if either throws, make `CopySection` total by clamping to the script's bounds - do not swallow the failure silently.
- **`GrantInOperatorReloadTest`'s second case asserts the emitted script runs back in**, which it must continue to do - the emission changes from a reconstruction to the stored text. Its remark states the old behaviour as fact and has to be rewritten. Re-run that fixture.
- **The `DAE.Locator` tag on a loaded operator.** `GetLocator` *removes* the tag from the metadata as it reads it, which is new behaviour for the load path (the tag used to be left on the loaded operator's metadata and re-added by `SaveLocator`). Check that the operator's metadata after a load does not end up carrying the tag twice or losing it: `SaveLocator` only writes when `_locator != null`, which it now is.
- **The plan cache.** A cached plan is handed a fresh `SourceContext` on reuse (`ServerProcess.PrepareStatement`, `:1041`); it does not go through this push. No interaction, by inspection.

## Tests it owes

A ported subsystem whose behaviour changes owes a characterization test. Two cases in one new fixture in `tests/DAE.Server.Tests`, each over a `TestServerInstance` of its own because they stop and start the server (follow `GrantInOperatorReloadTest`):

- **An operator keeps the text it was written with across a restart.** Create an operator whose body carries a comment and a layout the emitter would not reproduce; stop and start the server; call it (which loads it) and assert `Script` of it contains the comment. This is the one assertion that distinguishes the stored text from a reconstruction.
- **An operator loaded from the catalog keeps its recorded position.** Create an operator through a script given a debug locator, restart, load it, and assert its locator is the recorded one rather than `operator:<name>@0:0`. Reach the locator the way a test can - through the operator resolved from the catalog on the engine-side process, or through `Debug.GetSource` of the locator - rather than by reaching into the device session.

No test for the application-transaction arm: it is the same two lines of `ProcessSourceContext` reached from a second caller, and the operator case above already pins them. Say that in the handoff.

## Documentation

- **Migration note, same commit.** `docs/migration-notes/d4-language/printed-and-scripted-d4.md` - the page for the D4 the server writes out rather than runs. The entry: an operator that has been through a catalog load is now scripted as the text its author wrote, where it used to be rebuilt from the compiled form. `Look for` has no literal string an application contains; use the `nothing literal - <how to tell instead>` form, naming the comparison that tells (a create script taken after a restart that differs from one taken before it). Run `python tools/docs-migration-notes/check_notes.py` afterwards.
- No architecture page: this ticket restores intended behaviour at one line rather than introducing a mechanism. The mechanism page is `2-feat-compile-errors-carry-the-source-they-came-from`'s.

## TODO

- Read `Compiler.Compile` (`:615`-`:670`), `Plan.PushSourceContext`, `ProcessSourceContext` (`:6724` and `:7072`), and both callers that push a context, and confirm the three push sites are still the only ones.
- Change the push in `Compiler.Compile` to inherit, with the comment above.
- Check `SourceUtility.CopySection` against a stored operator at the end of a script and a single-line one; clamp it if either throws.
- Write the two cases above; rewrite the remark on `GrantInOperatorReloadTest.AnOperatorThatGrantsCanBeScriptedAfterARestartAndTheScriptRunsBackIn` that states the old behaviour.
- Add the migration-notes entry and run the notes check.
- `dotnet build Dataphor.slnx`, then the targeted tests only: the new fixture and `GrantInOperatorReloadTest` by name, plus the coverage scripts that create operators (at least `ErrorLocations`, which creates one, through `--filter`). Name the filters in the handoff.
