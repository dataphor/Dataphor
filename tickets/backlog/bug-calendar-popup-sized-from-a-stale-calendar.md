description: The little calendar that drops down from a date box is cut off along the bottom, so the "Today" line at its foot is partly missing.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/DBDateLookup.cs
repro: verified
severity: cosmetic
likelihood: normal-use
tradeoffs: A strip along the bottom of a drop-down calendar, on a control an application only uses if it puts a date lookup on a form; the fix means sizing a window from a control that has not finished deciding how big it is, which is fiddlier than it sounds and easy to get wrong in the other direction.
----
# The date lookup's calendar popup is too small for its calendar

## What a user sees

A date lookup - a date box with a calendar button beside it - drops down a small borderless window holding a month calendar. That window is shorter than the calendar inside it, so the bottom of the calendar is cut: at a 100 % display scaling about 20 pixels go missing, which is the row at the foot that shows today's date.

## Why

The popup sizes itself from the calendar it has just created, in its own constructor, before the calendar has a window of its own. A month calendar at that moment reports a default size rather than the size it will actually draw at: measured 2026-11-29, 176 pixels wide with no window handle, where it settles at 192 x 175 once it has one (at 96 dots per inch). The popup is sized from the first number and never revisited, so it is built 20 pixels short and stays that way.

Measured 2026-11-29, popup against the calendar it holds:

| Display | Popup | Calendar settles at | Cut by |
|---|---|---|---|
| 100 % (96 dots per inch) | 196 x 155 | 192 x 175 | 20 |
| 200 % (192 dots per inch) | 396 x 314 | 404 x 317 | 3 |

**Not caused by the display-resolution work, and much smaller after it.** Before `ui-client-dpi-mode` the popup came out 198 x 157 against a 404 x 317 calendar at 200 % - less than half the size it needed - because the number read in the constructor barely changes with the resolution. The scaling baseline that ticket added corrects nearly all of that, which is why the shortfall at 200 % is now smaller than at 100 %. The arithmetic itself (`calendar width + 20`, `calendar height + 2`, both read too early) is untouched and is the defect. There is a `NOTE:` at the site.

## What "fixed" means

The popup is as tall and as wide as the calendar it shows, on any display, with the same small margin around it that it has today. That means taking the calendar's size after it has settled - once it has a window, or by asking it what size it would prefer - rather than in the middle of the constructor.

Two things to be careful of. The `+ 20` and `+ 2` are pixel constants, so they are a margin that shrinks as the display scaling rises; whoever fixes this should decide whether they are a margin at all or were themselves compensation for the stale size. And this popup carries a 96-dot-per-inch scaling baseline precisely because the number it reads is resolution-independent - if the sizing starts reading a real size instead, that baseline is then scaling a physical size and has to go in the same change.

## How to see it

Open any form with a date lookup (`Sample.Components`' element forms have one) and click the calendar button. Or construct `CalendarPopup` with any control as its parent, create its window handle, and compare its client size with its one child's bounds. The existing test fixtures do not cover it: `CalendarPopup` has no parameterless constructor, so the pass that constructs every control skips it, and it is in the control library rather than the client library the geometry assertion runs over.
