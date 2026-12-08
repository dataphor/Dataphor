description: The automated check that looks for controls drawn outside the window that holds them measures some of them before Windows has told them how big they really are, so a whole kind of clipped control slips past it unnoticed.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/ControlConstruction.cs, tests/UI.Tests/ControlConstructionTest.cs, tests/UI.Tests/WindowsFormConstructionTest.cs, tests/UI.Tests/DataphoriaFormConstructionTest.cs
tradeoffs: Making the pass create a window for every nested control means re-measuring and re-recording the geometry lists of three assemblies, and those lists would probably grow with entries nobody has looked at yet; only the handful of controls whose size Windows decides are affected, so a maintainer could reasonably say the churn costs more than the reach is worth.
----
# The geometry pass measures nested controls before they have windows

`tests/UI.Tests/ControlConstruction.cs` holds the shared pass that every control in three assemblies goes through. One half of it, `AssertEveryChildFitsWhereItIsDrawn`, is the general guard against a control being drawn outside the window that holds it: it walks each constructed control's children and reports any whose bounds fall outside their parent's client area, matched against a recorded list in each calling fixture.

Some controls do not know their own size until Windows gives them a window. A `MonthCalendar` is the clear case: with no window it reports a placeholder - 178 by 155 at 100 % scaling - and only once it has one does it ask Windows how big a month is and resize itself, to 227 by 162 at 100 % with visual styles on. Anything sized from the placeholder is wrong, and anything *measured* at the placeholder looks right when it is not.

The pass measures at the placeholder. Measured 2026-12-08 with the fixture's exact sequence - the offscreen host form, `control.Handle`, then `control.CreateControl()` - the control under test gets a window, because its handle was read, but none of its descendants do: `DateLookup`'s two children both come back with no window, and a `MonthCalendar` placed inside a `Form` treated the same way stays at its placeholder size. `Control.CreateControl()` needs the chain of parents to be visible, which under a host form that is never shown it is not, and reading the handle first does not change that. The helper's own documentation says the opposite, and `bug-calendar-popup-sized-from-a-stale-calendar` corrects that paragraph; this ticket is about the reach rather than the wording.

## Why it is worth closing

It is the reason a real, shipped defect was invisible to a pass written to catch exactly that defect. The date lookup's calendar popup was built 31 pixels too narrow and 7 too short, cutting a whole column of days off the calendar inside it, for as long as it has existed. Two separate things hid it: the popup has no parameterless constructor, so the pass never constructed it at all, and - the part this ticket is about - even if it had, the pass would have read the calendar at its placeholder size inside the too-small window and recorded a fit.

So the guard currently proves less than its name suggests, in a way nobody can tell from reading the recorded lists.

## What a fix has to settle

Not prescribed here, but these are the questions a fix runs into, and they are why this is not a one-line change.

- **How to give nested controls windows under a host that is never shown.** `Control.CreateControl()` will not do it. Showing every host form during the pass is one answer and an unattractive one: three assemblies' worth of windows flashing up during a test run, on a machine or a continuous-integration image that may not have a desktop. Reading each descendant's `Handle` in turn is another, and is cheap, but it is a different thing from what the real program does and may not be equivalent for every control.
- **What the recorded lists become.** All three fixtures - `ControlConstructionTest`, `WindowsFormConstructionTest`, `DataphoriaFormConstructionTest` - carry lists of children recorded as falling outside their parent, each with a comment explaining why that entry is an artefact rather than a defect. Every one of those has to be re-measured, and the lists will probably grow. Each new entry is then a judgement: a real clipped control, or another artefact of measuring something in isolation.
- **Whether the cost lands anywhere else.** Creating a native window for every nested control in three assemblies is work the pass does not do today, and the pass already runs over dozens of controls.

## What it would be worth

The class it would catch is "a control sized from, or measured at, a size Windows has not yet decided". That is narrow - the native controls, chiefly month calendars and date-time pickers - but it is the class that produced the one defect of this kind found so far, and a guard that catches it is a guard that keeps catching it, where a point fix to one popup is not.
