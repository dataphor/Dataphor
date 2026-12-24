description: When a screen stops sharing another screen's data, it goes on listening to it instead of stopping - so it keeps reacting to data it is no longer attached to, and can be asked to react after it has been closed.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Data.cs
repro: static
severity: wrong-result
likelihood: unusual
tradeoffs: No form document in this repository uses the feature at all, so nothing here can reproduce it and nothing here would notice the fix; a maintainer may reasonably wait for a real application to report it rather than change a path no test covers.
----
**Gardener, 2026-12-24:** In the 4.0 release cut. Correction to `likelihood:` - existing applications do use `sourcelinktype="Surrogate"`, so this is reachable outside this repository even though no form here uses it.

# Unlinking a shared data source subscribes to it again

A form element can be told to take its data from another form's data source rather than open its own - `sourcelinktype="Surrogate"` in a form document, which is one of the three values that attribute accepts. The client implements it by handing the one source a reference to the other: `Source.Surrogate`. While that reference is set, the sharing source listens to the shared one, so that it follows along when the shared data is reopened.

When the reference is cleared - which is what happens when the element is deactivated, or when it is pointed at a different source - the sharing source is supposed to stop listening. It does not. The line that should remove its listener **adds a second one** instead (`src/client/Frontend.Client/Data.cs:1369`, inside the `Surrogate` property's setter: the handler for the disposal notification is correctly removed on the same two lines, the handler for the data notification is added). Both arms of the setter add, neither removes.

Two consequences follow, and only the second is visible to a user:

- The shared source accumulates listeners. Each time the link is made and broken, two more are added, and none is ever taken away. They point at a source that is no longer attached to it, which also keeps that source alive for as long as the shared one lives.
- A source that has been unlinked still reacts when the source it used to share is reopened: it rebuilds its own data at that moment. If the unlink happened because the form it was on was being closed, the reaction reaches a node that has been shut down.

## Why this is being filed rather than fixed

It was found while reading the same property for `bug-form-designer-save-writes-the-forms-runtime-state`, which changes nothing about it. The fix is one operator at one line, but this project's rules ask a bug fix for the reproduction of the bug, and there is nothing in the repository to reproduce it with: measured 2026-12-08, all 39 `sourcelinktype` attributes in the 54 form documents and their customizations under `libraries`, `samples` and `tests/libraries` say `Detail`, and the word surrogate appears in none of those three trees in any form. So a reproduction has to be a form document written for the purpose, with a form interface that shares another form's main source, started against a real server - the shape `FormSaveRuntimeStateTest` now has for its last two cases - and that is more work than the fix.

`repro: static` for that reason: this is read off the code and the setter's own symmetry, not seen in a running client.

## What correct behaviour is

Clearing or replacing `Source.Surrogate` leaves the source it used to share with no reference to the source that let it go: the unlinked source does not rebuild its data when the one it used to share is reopened, and making and breaking the link any number of times leaves the shared source with as many listeners as it started with.
