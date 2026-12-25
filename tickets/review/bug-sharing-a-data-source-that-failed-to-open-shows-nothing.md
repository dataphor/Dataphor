description: When a screen shares another screen's data and that data could not be loaded, or was never given a query, the screen now loads its own data as it did in version 3.1, instead of showing nothing.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Data.cs, tests/UI.Tests/SourceSurrogateTest.cs, docs/migration-notes/forms-and-the-windows-client.md, tools/docs-migration-notes/pages.tsv
difficulty: easy
repro: verified
severity: wrong-result
likelihood: unusual
----
# Sharing a data source that has no data shows nothing

A form element with `sourcelinktype="Surrogate"` makes one form's source (the *sharing* source) take its data from another (the *shared* source), by setting `Source.Surrogate`. A shared source that failed to open, or has no query, no longer turns its own `Enabled` off, so the sharing source used to share its missing view instead of opening its own query.

## What changed

- `src/client/Frontend.Client/Data.cs`: a private field, `Source._hasNothingToShow`, records that the last attempt to build a view ended with none. Only `InternalUpdateView` writes it: cleared at the start, set when there is no expression, and set in the `catch` around the open before `OnUpdateView` is raised, because the sharing source decides inside that event. `ShouldShareSurrogate()` reads it and replaces the `Enabled`-only test. The old `NOTE:` that left this question open is gone.
- A shared source that has not opened yet is still waited for, so the sharing source does not run its own query while a form is starting.
- The surrogate entry in `docs/migration-notes/forms-and-the-windows-client.md` states the two remaining differences from 3.1, and its key in `pages.tsv` is updated.
- `docs/architecture/frontend.md` is unchanged: it is almost at its word limit and the code comments cover the new field.

## Tests, in `tests/UI.Tests/SourceSurrogateTest.cs`

- `ASharingSourceOpensItsOwnViewWhileTheSharedOneHasNone` (two cases: a query naming a missing table, and no query) - the reproduction. The sharing source opens its own view whether linked before or after the form opens, switches to the shared view once that has a working query, and neither `Enabled` is written.
- `ASharingSourceWaitsForASharedOneThatHasNotOpenedYet` - it shows nothing, then the shared view, and never opens its own.
- `ASharingSourceClosesItsOwnView` existed already; it moved onto the shared helper `OnAForm` with its assertions unchanged. The helper's form lists `Sharing` before `Shared`, the reverse of before.

Run: `dotnet build Dataphor.slnx` (Debug, 0 errors), then `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~SourceSurrogateTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~SourceActionReferenceTest|FullyQualifiedName~FormActivationRoundTripTest"`: 103 passed, 0 failed. After that run only a comment line in `Data.cs` changed, and `Frontend.Client` was built again. `check_notes.py` and `check_size.py` report no errors. The fix stage ran the reproduction against the unfixed code and saw it fail; this stage did not repeat that.

## Known gaps

- `ISource` is unchanged, because a new member would break extensions that implement it. For an `ISource` that is not a `Source`, `Enabled` alone still decides.
- The field is not cleared when a form closes, so a source that failed still counts as having nothing. If its form is opened again, a source sharing it that opens first runs its own query before switching over. Deliberate; not tested.
- If the shared source's open fails and the sharing source's own query then fails too, inside that notification, only the shared source's error is reported: the `catch` around the notification discards the second. Read from the code, not tested.
- The tests set `Source.Surrogate` directly. No test goes through a form element's `sourcelinktype`, and the migration note's first difference (a sharing source with no query of its own shows the shared data) is read from the code, not tested.
