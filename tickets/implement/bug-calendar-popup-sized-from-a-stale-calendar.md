description: The little calendar that drops down from a date box is cut off - a whole column of days is missing - and when the date box is near the bottom of the screen the calendar jumps to the top of the screen instead of appearing next to it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/DBDateLookup.cs, tests/UI.Tests/ScalingBaselineTest.cs, tests/UI.Tests/ControlConstruction.cs, docs/architecture/high-resolution.md, docs/migration-notes/forms-and-the-windows-client.md
repro: verified
difficulty: medium
----
# The date lookup's calendar popup: size it from a calendar that has finished deciding how big it is

A date lookup is a date box with a calendar button beside it. Clicking the button drops down a small borderless window - `CalendarPopup` in `src/windows/DAE.Client.Controls/DBDateLookup.cs` - holding a single `MonthCalendar`. Two things about that window are wrong, both in the same twenty lines, and the second gets worse once the first is fixed. Everything below was measured on 2026-12-08 with a throwaway Windows Forms program that constructs the shipped `CalendarPopup` out of `Alphora.Dataphor.DAE.Client.Controls.dll` and reads its geometry back.

## Arm one: the popup is sized from a calendar that has not settled

### What a user sees

Worse than the originating ticket said, because that ticket's numbers were taken in a process without visual styles and the real client has them on (`Start.Main` calls `ApplicationConfiguration.Initialize()`, and so does Dataphoria's `Program`). Captured with `PrintWindow` at 100 % scaling, with visual styles, the popup shows **Sunday through Friday only**: the Saturday column and the forward-month arrow are outside the window, and the "Today" line along the foot is cut as well.

| Display | What the popup is | What the calendar settles at | Cut off, right x bottom |
|---|---|---|---|
| 100 %, visual styles (the client) | 196 x 155 | 227 x 162 | 31 x 7 |
| 200 %, visual styles (the client) | 396 x 314 | 404 x 317 | 8 x 3 |
| 100 %, no visual styles (`tests/UI.Tests`) | 196 x 155 | 192 x 175 | 0 x 20 |
| 200 %, no visual styles | 396 x 314 | 369 x 347 | 0 x 33 |

The settled size depends on the display scaling **and** on whether visual styles are on, so the shortfall is a different shape in each of those four combinations. **Nothing in this work may assert a pixel size.** The invariant to hold is that the calendar's bounds fit inside the popup's client rectangle.

### Why

The constructor does this:

```csharp
_calendar = new MonthCalendar();
...
_calendar.Parent = this;
AutoScaleMode = AutoScaleMode.Dpi;
AutoScaleDimensions = new SizeF(96F, 96F);
Width = _calendar.Width + 20;
Height = _calendar.Height + 2;
```

A `MonthCalendar` with no window of its own reports a placeholder - 178 x 155 at 96 dots per inch, 180 x 157 at 192 - and only asks Windows how big a month actually is once it has a window, at which point it resizes itself. `MonthCalendar.PreferredSize` and `GetPreferredSize` are no help: both return that same placeholder while there is no window (measured, all four combinations). So the two lines above read a number that is about to change and never look again.

The `+ 20` and `+ 2` are not a margin. `CreateParams` adds `WS_BORDER` to this borderless form, which costs exactly 1 pixel on each side: measured, `Size - ClientSize` is 2 x 2 once the window exists. So `+ 2` is the border and `+ 20` is 18 pixels of slop around a stale number. A correct fix needs neither constant - the calendar is the only child and sits at the origin, so the popup's client area should simply *be* the calendar's size.

### What to do

Settle everything in the constructor, before the form is ever laid out:

```csharp
// A MonthCalendar reports a placeholder size until it has a window of its own, and resizes itself to a real month
// once it has one; the form's handle has to come first so that ClientSize accounts for the border CreateParams adds.
IntPtr formHandle = Handle;
IntPtr calendarHandle = _calendar.Handle;
ClientSize = _calendar.Size;
```

in place of the `AutoScaleMode` / `AutoScaleDimensions` / `Width` / `Height` block, keeping it inside the existing `SuspendLayout()` ... `ResumeLayout(false)`.

**Why in the constructor and not later.** Four placements were measured against both arms, at both scalings, with and without visual styles. Sizing on the calendar's `SizeChanged`, in the form's `OnHandleCreated`, or in `OnShown` all produce an exactly-fitting popup - and all three leave the popup **mis-positioned**, because the code that positions it (arm two) runs in `OnLayout`, and with no size set in the constructor the first `OnLayout` fires *before* `OnHandleCreated` with the form still at its default 300 x 300. At 200 % that put the popup off the screen entirely. Settling in the constructor is the only placement where the one `OnLayout` that positions the window sees the final size. Letting the form size itself (`AutoSize` with `AutoSizeMode.GrowAndShrink`) also fits, but overshoots by 9 pixels in each direction at 96 and 18 at 192, which is empty space inside the border.

**The 96-dot-per-inch scaling baseline has to go in the same change**, and this is the measurement the originating ticket asked for. Once the popup's size comes from a calendar that has already sized itself for the real display, that size is a physical one, and `AutoScaleMode.Dpi` against a 96-by-96 baseline doubles it: measured at 200 %, the constructor fix with the baseline still in place produces an 810 x 636 window around a 404 x 317 calendar. With the size assigned after the scale has happened instead (the `SizeChanged` and `OnHandleCreated` placements), the baseline makes no difference at all - identical geometry with and without it, in all four combinations - so it is either harmful or inert and in neither case earns its place. Remove both lines, and leave a `NOTE:` at the site saying why this form has no baseline when the others in `src/windows` do: its size is read from a control that has already sized itself for the display.

Removing the baseline means two recorded places change with it:

- `tests/UI.Tests/ScalingBaselineTest.cs` - drop `"src/windows/DAE.Client.Controls/DBDateLookup.cs"` from `_carryingAScalingBaseline`. The list is matched both ways on purpose, so this is a deliberate diff rather than a surprise.
- `docs/architecture/high-resolution.md` - its first paragraph lists the dialogs carrying a baseline and names "the controls library's file dialog and calendar popup". The calendar popup is no longer one of them, and the page is the right place for one sentence on why: a window sized from a native control's settled size must not then be scaled again.

## Arm two: a lookup near the bottom of the screen drops its calendar at the top of the screen

Same twenty lines, same site, and the size fix makes it easier to hit because the popup is now taller. In `CalendarPopup.OnLayout`:

```csharp
Point location = _parent.PointToScreen(Point.Empty);
location.Y += _parent.Height;
...
if (location.Y + Height > screen.WorkingArea.Bottom)
    location.Y = Top - _parent.Height - Height;
```

The popup normally hangs below the date box, and the branch is meant to flip it above when there is no room below. But it computes the flipped position from `Top` - the form's own top edge, which has never been set and is still 0 - rather than from `location.Y`, which is where the bottom of the date box is. So the branch yields a large negative number, the clamp two lines down pins it to the top of the working area, and the calendar appears at the very top of the screen.

Measured on a 1920 x 1040 working area, with a date lookup whose top is at y = 1011: the popup appears at y = 0, about a thousand pixels from the box it belongs to.

The fix is `location.Y` in place of `Top`:

```csharp
location.Y = location.Y - _parent.Height - Height;
```

which places the popup's bottom edge exactly on the top edge of the date box. Measured with that line and the arm-one fix together: at 100 % the popup lands at y = 847 against a lookup top of 1011 and a popup height of 164, flush against the box; at 200 % likewise. The existing clamp to the top of the working area stays as the fallback for a screen with no room either way.

## The reproduction test

A new fixture under `tests/UI.Tests`, one case per arm. Both need the popup to be **shown**: the calendar creates its window, and so settles, only when the popup becomes visible. The existing `ControlConstruction` sequence - force the handle, then `CreateControl()` - does **not** do it (see the note below), and nor does `Application.DoEvents()` add anything; `Show()` alone is enough, measured. `tests/UI.Tests/AttachedDataViewTest.cs` already shows a form, so there is precedent.

- **The calendar fits inside the popup.** Construct a `CalendarPopup` over a host control, `Show()` it, assert `new Rectangle(Point.Empty, popup.ClientSize).Contains(calendar.Bounds)`. Containment, never a pixel size - the four combinations in the table above all give different sizes, and `tests/UI.Tests` is the no-visual-styles 96-dot-per-inch row of it, where the shipped code is 20 pixels short at the bottom. Verified to fail on the shipped code and pass on the fix in all four.
- **A lookup at the bottom of the screen gets its calendar next to it.** Show a host form flush with the bottom of the working area, put a `DateLookup` in it, show a `CalendarPopup` over the lookup, and assert the popup is inside the working area and flush against the lookup - its bottom edge on the lookup's top edge, or its top edge on the lookup's bottom edge. Guard the case against a screen with no room above the lookup (ignore rather than fail) so it does not become a statement about the machine.

The popup closes itself on `OnDeactivate`, so read the geometry immediately after `Show()` and dispose it; the measurements above were taken that way without trouble.

## A claim in the shared test helper that this investigation disproved

`ControlConstruction.ForEachConstructedControl` in `tests/UI.Tests` documents its handle dance as: "Forcing the handle first is what makes `Control.CreateControl` do its work: CreateControl is a no-op while the control's visible chain is false, which it is under a host form that is never shown, and it ignores that only once the handle exists. Together they run the handle, layout and paint setup - so without both, a geometry pass would read every child at the coordinates it was constructed with."

That is not what happens. Measured with the fixture's exact sequence - the offscreen host, `control.Handle`, `control.CreateControl()` - the control under test gets a window because its `Handle` was read, and `CreateControl()` does nothing at all: `DateLookup`'s `SpeedButton` and `DBDateTextBox` both come back with no window, and a `MonthCalendar` inside a `Form` treated the same way stays at its 178 x 155 placeholder. `Control.CreateControl()` requires the visible chain, which under a host that is never shown is false, and reading the handle does not change that.

It matters here because it is the second reason this defect was invisible: even if `CalendarPopup` had the parameterless constructor the pass needs, the pass would have read the calendar at 178 x 155 inside a 196 x 155 client area and called it a fit. Correct the paragraph to what was measured and leave a `NOTE:` saying what the pass therefore does not see - a child whose size is decided by its own native window. Making the pass see it is a larger change and is `debt-geometry-pass-reads-children-before-they-have-windows` in `backlog/`.

## Migration note

The popup is visibly different - larger, and in a different place when the date box is low on the screen - so `docs/migration-notes/forms-and-the-windows-client.md` owes an entry, in the same commit. There is no literal string an application would contain, so it takes the `nothing literal - <how to tell instead>` form: an application is affected if any of its forms has a date lookup. Check whether the *What will have changed under you* chapter of `docs/migrating-to-4.0.md` already names that page; it has to if a `nothing literal` entry lands there. Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` afterwards.

## TODO

- Replace the `AutoScaleMode` / `AutoScaleDimensions` / `Width` / `Height` block in `CalendarPopup`'s constructor with the handle-then-handle-then-`ClientSize` sequence above, inside the existing layout suspension. Leave a `NOTE:` saying why there is no scaling baseline here, and a second one that the size is read from the one child: a popup that ever gains a second child has to size itself from more than `_calendar`.
- Replace `Top` with `location.Y` in the screen-bottom branch of `CalendarPopup.OnLayout`.
- Drop `src/windows/DAE.Client.Controls/DBDateLookup.cs` from `_carryingAScalingBaseline` in `tests/UI.Tests/ScalingBaselineTest.cs`.
- Add the two-case fixture described above under `tests/UI.Tests`. Confirm each case fails on the shipped code before the fix and passes after - containment and adjacency, no pixel constants.
- Correct the handle-dance paragraph in `tests/UI.Tests/ControlConstruction.cs` to what was measured, with a `NOTE:` for what the geometry pass therefore cannot see.
- Update the first paragraph of `docs/architecture/high-resolution.md`: the calendar popup is no longer among the dialogs carrying a baseline, and say in one sentence why a window sized from a settled native control must not be scaled again.
- Add the entry to `docs/migration-notes/forms-and-the-windows-client.md`, extend the guide chapter's page list if it does not already name that page, and run `check_notes.py` and `check_size.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set: the new fixture, `ScalingBaselineTest` and `ControlConstructionTest`. Both existing fixtures pass at HEAD (3 cases, 436 ms, measured 2026-12-08), so a failure in them is this ticket's. Name the filters used in the handoff.
