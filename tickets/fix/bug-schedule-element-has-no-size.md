description: The scheduling calendar can only be shown as a form's single element; put inside a tab or a column it collapses to nothing, and a form document has no way to give it a size.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Schedule.cs, src/windows/Frontend.Client.Windows/Element.cs
repro: verified
severity: edge-case
likelihood: normal-use
tradeoffs: Nothing in this repository uses these four node types and no customer application is known to, so a maintainer may reasonably leave them as they are; and giving an element a size is a published surface, so whatever is added has to be lived with.
----
# A schedule element gets no height unless it is the form's only element

Seen on screen in `35.2-ui-windows-client-runs`, 2026-11-29.

Four node types draw the scheduling calendar: `scheduledaygrouped`, `scheduleweekgrouped` and the two verbs that hang off them. Put one inside a `notebookpage` inside a `column` - an ordinary way to lay a form out - and the control is created, hosted and given the full width, and **two pixels of height**. Nothing is on screen. Make the same element the form's root and it fills the client area and draws correctly.

## What was measured

The element host is a real window either way: with the element inside a notebook page the client's window tree carries `HwndWrapper[WindowsClient;;…]` at 877x2, and with it as the root element the same window is 881x441 and the calendar draws.

The reason is in the class, not in the hosting. `ScheduleDayGrouped` derives from `Element` and overrides none of the three size members, so it inherits `Element`'s defaults, where `InternalNaturalSize` is `new Size(0, 0)` and both `InternalMinSize` and `InternalMaxSize` return it. A `column` gives each child its natural height, so the child gets zero; a form gives its root element the whole rectangle whatever it asks for, which is why the root case works.

`ScheduleWeekGrouped` derives from `ScheduleDayGrouped`, so it is the same element with a different control, and both verbs are non-visual children of these two.

**This is not something the port changed** - the class has always been this shape - and it is one reason nothing in the repository ever hosted one.

## What a fix has to decide

A form document cannot ask for a size today: the element publishes no `width` or `height`, and neither does the base `Element`. So a fix is one of

- **give the element a sensible natural size and an unbounded maximum**, so that a container gives it room and a form stretches it, with no new attribute; or
- **publish a width and a height** the way `htmlbox` publishes `pixelwidth` and `pixelheight`, which is the nearest precedent among the Windows elements; or
- **both** - a default natural size that a document can override.

Either of the last two adds an attribute to a published node type, which is a compatibility surface and wants a migration note. Whatever is chosen, the probe document `tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd` is where to prove it: it currently has to make the schedule the form's only element, with a comment saying why, and a fix should let it sit beside something else.
