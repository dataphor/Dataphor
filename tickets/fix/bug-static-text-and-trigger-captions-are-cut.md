description: On a form built mostly of plain text labels and buttons, the Windows client cuts the label text across the middle and cuts the end off button captions, so a form that should read cleanly is partly unreadable.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/StaticElement.cs, src/windows/Frontend.Client.Windows/Element.cs, tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd
repro: static
----
# A plain text label is drawn too short and a button caption is cut off

Two things seen on screen in `35.2-ui-windows-client-runs` (2026-11-29, now complete), driving `tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd` in the Windows client:

- A `statictext` holding "Nothing has run yet." was laid out **11 dots high** for a font whose own height is 13, so the text was cut across the middle.
- The trigger caption *Assign Grid Menus* drew as *Assign Gri* in a button **64 dots wide**.

Forms in `samples/` mostly escape both, because their text sits in titled boxes and groups that size themselves differently. A form built mostly of bare `statictext` and `trigger` elements — which is what the probe form is — does not.

## Why this is its own ticket

Both were originally filed as a second arm of `bug-grid-column-clips-its-last-character`, on the grounds that they were the same defect as a grid column coming out too narrow: an element's size computed from an *average* character instead of from the text it has to hold. **Measured 2026-12-08, offscreen at `Control.DefaultFont` (Segoe UI 9 point, font height 16) and again at 192 dots per inch, neither is produced by that arithmetic:**

- `StaticText.SetLabelText` for this form's `width="60"` label returns `Size.Ceiling` of **{116, 18}** — a height *above* the font's, not below it. The average-character multiply in that method only sets a generous wrap width (360 dots for 60 characters) and cannot shorten the measured height. So whatever made the label 11 dots high is downstream of the measurement: how the label's parent allocates height to it, or what the label is told to draw into.
- `Trigger.InternalUpdateText` measures the caption's own text, not an average character — `MeasureString("Assign Grid Menus")` is **107 dots**, and the button actually draws it at **106** (`TextRenderer`, which is how a Windows Forms button renders when compatible text rendering is off). So the natural width the trigger asks for is adequate, and a 64-dot button is the layout giving the element far less than it asked for.

That makes this a question about how the layout distributes space to elements that have asked for a size, which is a different site from the character-measurement one — hence a separate ticket rather than a second arm. Note that the numbers above were measured against the shipped arithmetic: `bug-grid-column-clips-its-last-character` widens what a character count measures to, so the label's measured *width* grows a little once it lands. Neither symptom here is expected to change with it, and this ticket is not waiting on it — but re-measure rather than quoting the figures above if that fix has already landed.

## What a reproduction pass has to establish

- **Both symptoms, offscreen if possible.** A Frontend element only takes a size once its node tree is activated, which needs a host and a session; `tests/UI.Tests` has no harness for that today, and `WindowsClientSmokeTest` starts the shipped client as a child process against a hosted server. Either is a route. Driving the real client by hand on the probe form is the route that produced the original observations and is the fallback.
- **For the label:** what height is the element actually allocated, and by which parent? The form's own layout, the containing `column`/`row`, or the element's own `InternalLayout`. `StaticText.InternalNaturalSize` is `_labelSize + GetOverhead()`, so compare the natural size it reports with the bounds it is handed.
- **For the trigger:** what width is the button allocated, against the 107-dot natural width it reports? A caption cut at exactly *Assign Gri* in a 64-dot button is roughly 60 % of what it asked for, which looks like a share of available space rather than a measurement being short by a few dots.
- **Whether both have one cause.** A parent that under-allocates both height and width to the elements inside it would explain both at one site; two separate under-allocations would be two arms of one ticket or two tickets. Settle that before filing, because it decides the shape of the output.
- **Which scaling it was at.** The original observations predate `ui-client-dpi-mode`, so they were taken with the client drawn at 96 dots per inch and stretched by Windows. Say which resolution any new measurement is at.

## Use cases

- A form whose elements are bare `statictext` and `trigger` nodes — no titled box, no group — shows every label's text in full and every button's caption in full.
- The probe form `ProbeControls.dfd` reads cleanly end to end, because that is the form a by-hand pass over the control set looks at.
