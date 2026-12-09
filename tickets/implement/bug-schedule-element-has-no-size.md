description: The scheduling calendar only shows up when it is a form's single element; put inside a tab or a column it collapses to nothing. Give it a default size and let it stretch, so a form can lay it out beside other things.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Schedule.cs, tests/UI.Tests/ScheduleElementSizeTest.cs, tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd, tests/UI.Tests/FormDocumentRoundTripTest.cs, docs/architecture/frontend.md, docs/migration-notes/forms-and-the-windows-client.md, docs/contributing/node-type-checklist.md
difficulty: medium
repro: verified
----
# Give the schedule element a size of its own

`ScheduleDayGrouped` and `ScheduleWeekGrouped` - the classes behind the form-document elements `scheduledaygrouped` and `scheduleweekgrouped` - override none of `Element`'s three size members, so they inherit `Element`'s defaults, where the natural size is `new Size(0, 0)` and the minimum and the maximum both return it. Every container asks a child for those three numbers and hands out space accordingly, so a schedule inside a container is given no room; only a form, which hands its root element the whole client rectangle whatever it asked for, shows one.

The fix is to answer those three questions the way the other fill-the-space elements do.

## The reproduction

Measured 2026-12-09, offscreen, with a throwaway program over the built client assemblies (`dotnet build Dataphor.slnx` first). The numbers below are device dots on a 192-dots-per-inch display, where 100 design dots are 200 device dots; at 96 dots per inch, which is what `tests/UI.Tests` runs at, halve them.

A dormant node answers all three questions without a host or a session, because `Element.NaturalSize`, `MinSize` and `MaxSize` only add the element's own margins to what the class returns:

| element | natural | minimum | maximum |
|---|---|---|---|
| `ScheduleDayGrouped` | 8x8 | 8x8 | 8x8 |
| `ScheduleWeekGrouped` | 8x8 | 8x8 | 8x8 |
| `HtmlBox`, for comparison | 208x208 | 208x208 | 208x208 |

8x8 is the element's four default margins of 2 design dots and nothing else: **the schedule asks for no size at all.** Two consequences follow, and both were measured by laying out a real `Column` holding one schedule (the element's `InternalLayout` overridden to record the rectangle it was handed instead of assigning it to the host control, which a dormant node does not have):

- a column 877x441 lays the schedule out to **869x0**, and a column 877x200 to 869x0 as well. The two pixels of height seen on screen in `35.2-ui-windows-client-runs` are the hosted WPF window's own floor inside a zero-height `ElementHost`.
- `FormInterface` with a schedule as its root element reports a natural size of **636x32** - which is `FormInterface`'s own 310-design-dot minimum width and 4-design-dot minimum height plus the form's margins. So a form whose root is a schedule asks to be a sliver too, and the 881x441 window the original observation was made in was a window already larger than its natural size, not one sized to it. **The element's missing size is the whole of the cause; the root-element case escapes it only because that path ignores what the element asked for.**

`Column.InternalLayout` is worth reading once before changing anything (`src/windows/Frontend.Client.Windows/Container.cs`): it weights each child's share of the available height by that child's *natural* height and then clamps the share to the child's `[MinSize, MaxSize]`. All three numbers therefore do a different job - the natural size is the share weight, the maximum decides whether the child may take slack, and the minimum decides whether it may be squeezed.

## Why not measure the hosted control

The obvious-looking answer - ask the WPF `Scheduler` for its desired size - does not work, and the measurements say why. `ScheduleTimeBar` generates time blocks from its start time (8:00 by default) until either midnight or the height it has been given runs out, so:

| available to the control | day view desires | week view desires |
|---|---|---|
| unconstrained | 169 x **1920** | 613 x **1920** |
| 877 x 441 | 167 x **441** | 611 x **441** |
| 877 x 2000 | 169 x **2000** | - |

Unconstrained it asks for 8:00 to midnight at 20 dots per 10-minute block, which is 1920 dots of height; constrained it asks for exactly what it was given, which is circular for a layout pass that is trying to decide what to give it. The control is built to consume whatever height it gets and draw the time blocks that fit. So the element's natural size has to be a stated default, not a measurement.

The widths in that table are useful though: the day view wants about 169 dots before any group columns (the time gutter), each group column has a 75-dot minimum, and the week view wants about 613 for its seven days. That is the evidence behind the default widths below.

## What to do

Override the three size members on `ScheduleDayGrouped`, in design dots through `DisplayScale.Dots` as every other fixed size in this client now is, and let `ScheduleWeekGrouped` override only the default width.

- **Natural size** - the element's share weight and what a form auto-sizes itself to. Recommended: **400 x 400** design dots for the day view and **650 x 400** for the week view. 400 wide holds the time gutter and three group columns; 650 holds the week's seven days; 400 high shows 8:00 to about 11:20 at the shipped 10-minute granularity. Follow `HtmlBox`'s shape for this - public `DefaultWidth`/`DefaultHeight` constants with a comment saying they are design dots for a 96-dots-per-inch display.
- **Maximum size** - must be effectively unbounded, or a container will never give the element any slack and this ticket's defect comes back in a stretched container. `Tree` and `Grid` use `WinForms.Screen.FromControl(Control).WorkingArea.Size` for this; **do not copy that form here** - it throws `NullReferenceException` on a dormant node (measured: `new Tree().NaturalSize` does), and the test below reads these properties on a dormant node deliberately. Use a screen metric that needs no control, `WinForms.SystemInformation.VirtualScreen.Size`, and say in a comment why it is not the `Screen.FromControl` idiom.
- **Minimum size** - override it too, with a floor *below* the natural size, so that a container shorter than the element's preference shrinks it instead of overflowing. Recommended: **150 x 100** design dots; below that width the control scrolls horizontally rather than clipping, which its template already provides for (`HorizontalScrollBarVisibility="Auto"`). Leaving this member alone inherits the natural size as the minimum, and then a 200-dot-high column lays a 400-dot schedule out to 400 and it overflows - measured, with and without the floor:

| arrangement | as shipped | natural+max only | natural+max+floor |
|---|---|---|---|
| column 877x441 | 869 x **0** | 869 x 600 (overflows) | 869 x **433** |
| column 877x200 | 869 x **0** | 869 x 600 (overflows) | 869 x **200** |
| form with a schedule root, natural size | 636x32 | 824x632 | 824x632 |

(`natural+max only` and `natural+max+floor` above were measured with 400x300 design dots as the natural size rather than the 400x400 recommended; re-measure rather than quoting those two columns.)

Two mechanical notes about the file. `Schedule.cs` has `using System.Windows`, so `Size` and `Rectangle` in it are the WPF ones - the existing `InternalLayout` spells `System.Drawing.Rectangle` in full for that reason, and the new members must spell `System.Drawing.Size` in full or take an alias. And the file has no `using` for `DisplayScale`; `Element.cs` aliases it as `using DisplayScale = Alphora.Dataphor.DAE.Client.Controls.DisplayScale;`.

## No new form-document attribute

The ticket this came from asked whether the element should instead publish a width and a height the way `htmlbox` publishes `pixelwidth` and `pixelheight`. **It should not, and this ticket does not add one.** Once the element has a natural size and an unbounded maximum, a form document controls its size the way it controls a grid's or a tree's - by what it puts the element next to, and by how big the form is - which is how the rest of the layout is meant to work. An attribute is a published surface that has to be lived with forever, nothing in this repository or in any known application uses these nodes, and adding one later is additive and can be done when something actually needs it. A fixed `pixelheight` would also be the wrong shape for a control that draws as many time blocks as it is given room for.

If the review disagrees, that is a decision for `blocked/` with proposed attribute wording, not an edit to this ticket.

## The test

One new fixture, `tests/UI.Tests/ScheduleElementSizeTest.cs`, with the reproduction above as its assertion: a `Column` holding one schedule, laid out at a known rectangle, hands the schedule a height close to the column's rather than zero. That assembly is deliberately resolution-unaware (`WindowsFormsSetUp`), so design dots and device dots are the same number there and the expected values can be written as design dots.

The element's `InternalLayout` assigns to the `ElementHost` that only exists once the node is activated, so the test needs a small subclass that records the rectangle instead - a spy on the one member that needs a host, with the size members under test untouched. This shape is proven; it is what the measurements above were taken with:

```csharp
private class RecordingSchedule : ScheduleDayGrouped
{
	public Rectangle LaidOutTo;

	protected override void InternalLayout(Rectangle bounds)
	{
		LaidOutTo = bounds;
	}
}
```

Keep it to the one behaviour - a schedule inside a container is given a usable height. Assert both a container taller than the element's preference and one shorter than it, so the floor is covered too; do not add a second test that only restates the three size members.

Follow the fixture conventions of the assembly: the licence header, `[TestFixture]` with `[Apartment(ApartmentState.STA)]`, and a summary saying what the fixture is a statement about.

## TODO

- Read `Column.InternalLayout` and `AllocateProportionally` in `src/windows/Frontend.Client.Windows/Container.cs`, and `Element`'s `MinSize`/`MaxSize`/`NaturalSize` region, before editing - the three numbers are not interchangeable.
- Override `InternalNaturalSize`, `InternalMinSize` and `InternalMaxSize` on `ScheduleDayGrouped` in `src/windows/Frontend.Client.Windows/Schedule.cs`, with the design-dot constants and the comments described above; override the default width on `ScheduleWeekGrouped`.
- Add `tests/UI.Tests/ScheduleElementSizeTest.cs` with the column-layout reproduction.
- Change `tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd` so the schedule is no longer the form's only element: wrap it and a `statictext` in a `column`, which is the arrangement that failed. Leave `ProbeScheduleWeek.dfd` with its schedule as the form root, so both arrangements stay covered by a probe. The document declares `encoding="utf-16"` and is in fact ASCII bytes with CRLF endings - leave the declaration and the endings exactly as they are, and mind the `&#xA;` and `&#x9;` escapes inside the long `beginscript` attribute. Edit it with a script rather than by hand.
- The same document's `beginscript` carries a comment ending "because a schedule element has to be the form's only element", and the `ProbeScheduleEcho` table exists only to work around that. Correct the comment; reworking the echo scripts to display their answer in the new `statictext` instead of in the form's caption is optional and can be left for whoever next drives these probes - say which you did.
- `tests/UI.Tests/FormDocumentRoundTripTest.cs` records the known round-trip difference for that document by element path, as `interface/scheduledaygrouped(DaySchedule): ...`. Wrapping the element in a column changes that path - update the entry.
- Update `docs/architecture/frontend.md`: its layout paragraph currently cites the four `schedule*` elements as the example of an element that inherits `Element`'s zero and names this ticket. The sentence has to say what is true afterwards. The page is 1316 words of its 1500-word cap; run `python tools/docs-size-check/check_size.py`.
- Add a migration-notes entry to `docs/migration-notes/forms-and-the-windows-client.md` - a form document could notice this, both in a container and as a form root (a schedule-rooted form that was auto-sizing now opens around 400x400 design dots instead of 310x4). `Look for`: `scheduledaygrouped`, `scheduleweekgrouped`. That page is 3238 words of its 4000-word cap, so one entry fits; run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py` afterwards.
- Update the two `schedule*` rows of `docs/contributing/node-type-checklist.md` (lines about 116-117): the `scheduledaygrouped` row's "works, with notes" note describes exactly this defect and points at this ticket.
- Build (`dotnet build Dataphor.slnx`) and run the targeted tests: the new fixture, plus `FormDocumentRoundTripTest` and `FormDocumentNodeTreeTest`, which both read the probe document you change. Name the filters you used in the handoff.
