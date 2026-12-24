description: When a screen stops sharing another screen's data, it goes on listening to it instead of stopping, so its own data is reloaded whenever the other screen's is. While it is sharing, it can also leave its own data open and forgotten on the server.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Data.cs, tests/UI.Tests/SourceSurrogateTest.cs (new), tests/UI.Tests/FormSaveRuntimeStateTest.cs (pattern to copy), docs/migration-notes/forms-and-the-windows-client.md
difficulty: easy
repro: verified
severity: wrong-result
likelihood: unusual
----
# Unlinking a shared data source subscribes to it again

A form element with `sourcelinktype="Surrogate"` takes its data from another form's source instead of opening its own. The client does this by setting `Source.Surrogate` on the sharing source. While it is set, the sharing source listens to the shared one's `OnUpdateView` event and follows it when it reopens. No form in this repository uses it (all 29 `sourcelinktype` attributes in the 76 form documents say `Detail`, re-counted 2026-12-24), but existing applications do.

There are two defects, both in how `Source` (`src/client/Frontend.Client/Data.cs`) handles that property. Both were reproduced on 2026-12-24 with a temporary fixture, and both one-line fixes were applied, seen to work, and taken out again.

## Defect 1: the setter adds a listener where it should remove one

In the `Surrogate` setter, the arm for the old value has `_surrogate.OnUpdateView += ...`. It must be `-=`.

| Step | `OnUpdateView` listeners on the shared source | Times the sharing source rebuilt when the shared one reopened |
|---|---|---|
| linked once | 1 (fixed: 1) | 1 (fixed: 1) |
| unlinked | 2 (fixed: 0) | 2 (fixed: 0) |
| then linked to it and moved to another source, three times | 8 (fixed: 0) | 8 (fixed: 0) |

On a running form, an unlinked source that is still active replaced its own open view when the source it used to share reopened. With the fix it keeps its view.

One correction to the original report: **a closed form does not misbehave.** `SurrogateUpdateView` tests `Active`, which is false once the form's host is disposed, and reopening the shared source after that raised nothing. What a closed form does cost is memory: the leftover listeners keep the closed source alive for as long as the shared one lives.

## Defect 2: a sharing source does not close its own view

`ClearDataView` disposes the source's own view only when `_surrogate == null`. But `_dataView` is only ever assigned from `CreateDataView()`, so it is always the source's own and never the shared one. The extra test does nothing useful and causes this, measured on a running form:

- A running source that already has a view and is then linked keeps that view open on the server until it is unlinked or disposed.
- If the shared source is disabled while linked, the sharing source opens a view of its own. The next property change that rebuilds it (`UseBrowse` was used) overwrites `_dataView` without disposing the old one. That view was still active after the unlink **and after the form's host was disposed**.

The fix is to make the condition `if (_dataView != null)`. With it, all of those views were closed at the point they were replaced.

With both fixes in, `FormSaveRuntimeStateTest` and `FormActivationRoundTripTest` passed (77 cases).

## Tests

A new fixture, `tests/UI.Tests/SourceSurrogateTest.cs`, `[Apartment(ApartmentState.STA)]`, with one case per defect.

**Defect 1 needs no server and no form.** `Active` and `InternalUpdateView` are both virtual, so a small subclass is enough:

```csharp
private class ProbeSource : Source
{
	public int Updates;
	public override bool Active { get { return true; } }
	protected override void InternalUpdateView() { Updates++; base.InternalUpdateView(); }
}
```

The sources have no expression, so nothing is opened. Toggling `shared.UseBrowse` makes the shared source rebuild and raise its event. Set `sharing.Updates = 0` before each toggle, then assert: 1 while linked; 0 after `Surrogate = null`; 0 after being moved to a second source; and exactly 1 after linking and unlinking several times and linking once more. No reflection is needed.

**Defect 2 needs a server**, because it is about open views. Copy the host set-up from `FormSaveRuntimeStateTest.NewHost` and the way `ASaveDoesNotWriteWhyASourceCouldNotOpen` opens a form. One form with two sources (`TableDee` and `TableDum`) is enough: set `Surrogate` directly on the running source. Assert that:

- after linking, the source's previous view is no longer `Active`, and it shares the other's `DataView`;
- after `shared.Enabled = false` and a toggle of `sharing.UseBrowse`, the view it had in between is no longer `Active`.

The set-up took about 3 to 6 seconds.

## Migration note

Add one `done` row to `docs/migration-notes/forms-and-the-windows-client.md` (3,271 words by `wc -w`, limit 4,000), with `sourcelinktype`, `Surrogate` in the `Look for` cell. It should say that a source that stops sharing no longer reloads when the one it shared does, and that a source closes its own data as soon as it starts sharing, so its `EndScript` runs then rather than when the sharing ends. Nothing to do.

## Out of scope

The `NOTE:` in `InternalUpdateView` about a shared source that has no view is a separate question at a separate line. It is filed as `bug-sharing-a-data-source-that-failed-to-open-shows-nothing`. Leave that comment and condition alone.

## TODO

- Change `+=` to `-=` in the old-value arm of the `Surrogate` setter
- Drop `&& (_surrogate == null)` from `ClearDataView`
- Add `SourceSurrogateTest` with the two cases; confirm each fails without its fix
- Add the migration-notes row and run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`
- Build `Dataphor.slnx`, then run `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~SourceSurrogateTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormActivationRoundTripTest"`
