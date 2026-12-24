description: A screen that stops sharing another screen's data now really stops listening to it, and while it is sharing it no longer leaves its own data open and forgotten on the server.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Data.cs, tests/UI.Tests/SourceSurrogateTest.cs, tests/UI.Tests/SourceActionReferenceTest.cs, docs/migration-notes/forms-and-the-windows-client.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
difficulty: easy
repro: verified
severity: wrong-result
likelihood: unusual
----
# Unlinking a shared data source subscribed to it again

A form element with `sourcelinktype="Surrogate"` takes its data from another form's source: the client sets `Source.Surrogate` on the sharing source, which then follows the shared source's `OnUpdateView` event. No form in this repository uses it, but existing applications do.

## What changed

Two one-line fixes in `src/client/Frontend.Client/Data.cs`:

- **The `Surrogate` setter** removes its `OnUpdateView` listener from the old source. It used to add a second one (`+=` where `-=` was meant), so an unlinked source that was still active kept rebuilding with the other one.
- **`ClearDataView`** disposes `_dataView` whenever there is one, not only when no surrogate is set. `_dataView` is only ever assigned from `CreateDataView()`, so it is always the source's own view and never the shared one. The old test left that view open on the server while linked, and lost it altogether if the source rebuilt.

## Tests

`tests/UI.Tests/SourceSurrogateTest.cs` (new):

| Test | What it verifies |
|---|---|
| `ASourceFollowsOnlyTheSourceItIsSharing` | rebuilds caused by the shared source: 1 while linked, 0 after unlinking, 0 from the old source after moving to another, and 1 after several links and unlinks. No server or form |
| `ASharingSourceClosesItsOwnView` | on a running form over a hosted server: the view a source had before it was linked is closed, and so is the one it opened while the shared source was disabled |

Both were run before the fixes and failed for the expected reasons (2 rebuilds instead of 0 after unlinking; both views still active). Both defects were present in that run, not one at a time.

After the fixes: `dotnet build Dataphor.slnx` succeeded, and `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~SourceSurrogateTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormActivationRoundTripTest"` passed 79 of 79 in Debug.

## Documentation

- One migration note on `forms-and-the-windows-client.md` (3,402 words by `wc -w`, limit 4,000), with its line in `pages.tsv`. The migration-notes, docs-size, link and path-hygiene checks pass.
- `AGENTS.md`: the list of UI fixtures that host a server now has eight, with the new one named.

## Known gaps

- The tests set `Surrogate` directly. No test loads a document with `sourcelinktype="Surrogate"` and opens a second form through it, and nothing was driven by hand.
- That `EndScript` now runs when the sharing starts is stated in the migration note from reading the code (closing a view runs it, in `src/client/DAE.Client/View.cs`); no test asserts it.
- The `NOTE:` in `InternalUpdateView` about a shared source that has no view was left alone. It belongs to `bug-sharing-a-data-source-that-failed-to-open-shows-nothing`.

## Review findings

**Read:** the implement commit (`ticket(implement): bug-unlinking-a-shared-data-source-subscribes-to-it-again`), then the parts of `Data.cs` that create, close and share a view, and the source link classes that set `Surrogate`.

**The two fixes are right.** `_dataView` is assigned only from `CreateDataView()`, so closing it whenever it exists cannot close the shared source's view. The `Surrogate` setter now removes exactly what it added. The two tests check behaviour, not the implementation, and neither needed cutting.

**Found and fixed here (minor):** `Source.OnActiveChange` had the same mistake, with `+=` and `-=` swapped on the action's `Disposed` event. Disposing an action that had been replaced cleared the new one, and disposing the current one left the source holding it. The new test `tests/UI.Tests/SourceActionReferenceTest.cs` checks all 21 action properties of a source; before the fix `OnActiveChange` failed and the other 20 passed. It has a migration note and a line in `pages.tsv`.

**The rest of the class:** a throwaway script looked for property setters with the two operators swapped in every `.cs` file git tracks outside `legacy/`. `OnActiveChange` was the only one. The script matches the usual setter shape (`x.Event -=`, `x = value`, `x.Event +=`), so a setter written another way would not show up.

**Major findings, new tickets:** none. The one open question nearby, what to share when the shared source has no view, already has `bug-sharing-a-data-source-that-failed-to-open-shows-nothing`.

**Tripwires:** none added. The existing `NOTE:` in `InternalUpdateView` belongs to that ticket and was left alone.

**Documentation:** the implement stage's migration note matches the code; that closing a view runs `EndScript` was confirmed by reading `src/client/DAE.Client/View.cs`. The list of server-hosting fixtures in `AGENTS.md` is right, and the new test hosts no server. The migration-notes, docs-size, link and path-hygiene checks pass.

**Tests:** `dotnet build Dataphor.slnx` succeeded in Debug with 0 errors. One wider run in `tests/UI.Tests`, covering the source, form, attached-view, clipboard and Windows client smoke fixtures, passed 244 of 244 in 1 m 25 s: `--filter "FullyQualifiedName~.Source|FullyQualifiedName~.Form|FullyQualifiedName~AttachedDataViewTest|FullyQualifiedName~ClipboardActionTest|FullyQualifiedName~WindowsClientSmokeTest"`. No engine code changed, so no coverage scripts were run.

**Still not covered:** the first two known gaps above stand. No test opens a form through a document that says `sourcelinktype="Surrogate"`, and none asserts when `EndScript` runs.
