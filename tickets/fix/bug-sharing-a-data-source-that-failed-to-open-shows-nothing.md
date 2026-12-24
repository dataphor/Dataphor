description: When a screen shares another screen's data and that data could not be loaded, the screen now shows nothing. In version 3.1 it loaded its own data instead.
prereq: bug-unlinking-a-shared-data-source-subscribes-to-it-again
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Data.cs, tests/UI.Tests/SourceSurrogateTest.cs
repro: static
severity: wrong-result
likelihood: unusual
tradeoffs: It only matters when the shared data has already failed to load or was never given a query, so the user is usually looking at an error anyway, and showing nothing may be thought clearer than showing unrelated data.
----
**Gardener, 2026-12-24:** In the 4.0 release cut: existing applications share a data source this way, and 3.1 behaved differently.

# Sharing a data source that has no data shows nothing

A form element with `sourcelinktype="Surrogate"` takes its data from another form's source (the *shared* source) instead of opening its own. The element's form normally has a query of its own as well, which is used when there is nothing to share.

In 3.1 a source turned its own `Enabled` setting off in two situations: when its query failed to open, and when it was activated with no query. A source sharing it saw `Enabled` false and opened its own query. `bug-form-designer-save-writes-the-forms-runtime-state` stopped the running client from writing to `Enabled`, because the form designer was saving it into documents. That was right, but the sharing source still decides by that flag (`Source.InternalUpdateView`, the condition `(_surrogate != null) && _surrogate.Enabled`). It now sees an enabled source with no view, and shares the missing view.

The change was known. It was left as a `NOTE:` at that condition, to be decided "if a surrogate link is ever used", because no form in this repository uses one. On 2026-12-24 the gardener recorded that existing applications do, so that condition is met.

This was read from the code, not run. To confirm it: on a running form, link a source with a working query to one whose query names a table that does not exist, and look at the first one's `DataView`. It should be null today. The neighbouring case was run on 2026-12-24: when the shared source is disabled explicitly, the sharing source does open its own query.

## Expected behaviour

As in 3.1:

- The shared source is enabled and has a view: share it.
- The shared source is disabled, failed to open, or has no query: the sharing source opens its own query, if it has one.
- The shared source later gets a view: the sharing source switches to it.

Neither source's `Enabled` setting may be written by the running client.

## A case to be careful with

Testing only whether the shared source has a view is not quite the 3.1 rule. A shared source that has not opened *yet*, because its form is still starting, also has no view. In 3.1 the sharing source waited for it. If it opened its own query in that gap, it would run the query and any `BeginScript` once for nothing.

Replace the `NOTE:` at the condition when this is settled, and add a migration note only if the result still differs from 3.1.
