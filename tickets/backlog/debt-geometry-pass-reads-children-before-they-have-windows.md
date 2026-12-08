description: The automated check that looks for controls drawn outside or cut off inside the window that holds them has two blind spots: it measures some controls before Windows has told them how big they really are, and it only ever looks at one screen resolution. Both let a visibly broken control pass unnoticed.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/ControlConstruction.cs, tests/UI.Tests/ControlConstructionTest.cs, tests/UI.Tests/WindowsFormConstructionTest.cs, tests/UI.Tests/DataphoriaFormConstructionTest.cs, tests/UI.Tests/WindowsFormsSetUp.cs
tradeoffs: Either arm means re-measuring and re-recording the geometry lists of three assemblies, and those lists would probably grow with entries nobody has looked at yet - and the second arm also needs a second test process, because the screen resolution a process draws at can only be chosen once; a maintainer could reasonably say that for a handful of native controls and a handful of hand-drawn dialogs the churn costs more than the reach is worth.
----
# The geometry pass measures nested controls before they have windows

Two arms, both landing in the same helper and both forcing the same re-measure of the same three recorded lists, which is why they are one ticket: nested controls are measured before Windows has sized them, and everything is measured at one screen resolution only. Doing them separately pays for that re-measure twice.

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

## Second arm: everything is measured at one screen resolution

The pass runs in a process pinned to 96 dots per inch, which `tests/UI.Tests/WindowsFormsSetUp.cs` does deliberately and explains at length: without it the resolution changes part way through a run, and a geometry assertion would be a statement about the machine rather than about the code. The cost of that pin is that every number the pass records is a fact about 96 dots per inch, and nothing anywhere else in the suite measures geometry at a second resolution.

That would be harmless if a higher resolution were simply the same layout doubled, and it is not. These dialogs carry a 96-by-96 scaling baseline, so their fixed coordinates do double - but a control that sizes itself is re-measured from the live font instead, and the two answers disagree. Measured 2026-12-08 at a real 192 dots per inch, in the review of `bug-dialog-captions-drawn-for-the-old-font`: the connection alias editor's first explanatory paragraph is 85 dots tall at 96 and 166 at 192, not the 170 that doubling would give, because a wrapped line of the client's font is 15 dots at 96 and 32 at 192. So a caption with exactly the room it needs at 96 is two dots short per line at 192, and the pass cannot see it.

That is not hypothetical. It is the whole reason the three paragraphs of that dialog were given `MinimumSize`, `MaximumSize` and `AutoSize` rather than a taller fixed box: a fixed height cannot be right at both resolutions. The 96 half of that fix is held by this pass; the 192 half was measured by hand with a throwaway program and will not be re-checked by anything, so if the client's font or a font metric changes, the 96 half fails loudly and the 192 half fails silently.

### What this arm has to settle

- **A second resolution means a second process, not a second fixture.** The resolution a process draws at can be chosen only once and only before its first window, which is exactly what `WindowsFormsSetUp` guarantees for this assembly. So the pass cannot simply be run twice in one test run; the options are a second test assembly, a child process the fixture starts and reads back, or a manifest-level choice - and the choice has to work on a continuous-integration image whose display may be at 100 % anyway, which means asking Windows for a resolution rather than trusting the one the machine has.
- **What the recorded lists become.** Each of the three fixtures would need a second set of entries, or one set of entries that says which resolution it belongs to. Measured 2026-12-08, the lists are not the same at the two resolutions: in the never-shown state this pass measures, `EditAliasForm`'s `cbIsUserAlias` comes out 1016 dots wide inside a 650-dot panel at 192 and 257 inside 325 at 96, so a child recorded as outside its parent at one resolution need not be at the other.
- **Whether the shown state is the one worth measuring.** Several of these differences disappear once a form is actually shown - that same check box settles to 508 dots once it has been through a visible form's layout - which is the same question the first arm runs into from the other side.
