description: A data entry box asked to be a given number of characters wide is given exactly enough room for that many characters of text and nothing for the frame drawn around it, so the frame eats into the text and the last character is still partly cut off.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/BaseElement.cs, src/windows/Frontend.Client.Windows/Search.cs, src/windows/DAE.Client.Controls/BorderedControl.cs, tests/UI.Tests/CharacterWidthTest.cs
repro: static
----
# An element's declared width is spent entirely on text, leaving nothing for the control's own frame

## What is wrong

A form document declares a data control's width as a count of characters (`width="10"`, or the `Frontend.Width` tag a derived form puts on a column). `bug-grid-column-clips-its-last-character` fixed what that count is worth in dots: `CharacterWidths.DotsFor(n)` now answers what n average characters actually need in order to be drawn. For a grid column that is the whole story, because a grid column's width *is* its text area - the grid builds the header a cell padding wider on each side and takes one padding off each side again when it draws, so the two cancel.

For a titled data control it is not the whole story. `AlignedElement.GetControlNaturalWidth` answers `CharacterWidths.DotsFor(_width)`, and `TitledElement.InternalLayout` ends in `LayoutControl(bounds)`, which assigns `Control.Bounds`. So the number computed for the *text* becomes the control's **outer** width, and the control's own frame is then taken out of it: every bordered control in the client library defaults to `BorderStyle.Fixed3D` (`BorderedControl`), which is 2 dots a side, and an edit control keeps a further dot of internal margin. The text area ends up narrower than the characters the author asked for - the same shortfall, at a smaller size, that the grid-column ticket removed.

Measured 2026-12-08, offscreen, at 96 dots per inch, with the advance and overhead read off the font the measurement ran under and a real `TextBox` given the resulting width:

| Characters declared | Element width (`DotsFor`) | Text area the control has | Width that many digits need |
|---|---|---|---|
| 4 | 30 | 26 | 28.9 |
| 10 | 70 | 66 | 66.7 |
| 30 | 201 | 197 | 192.7 |

At four and at ten characters the text area is smaller than the text, which is exactly the reported shape of the original defect. Thirty escapes it only because a digit is a little narrower than the sample's average character and thirty of them bank enough slack to cover the border; whether a given width clips therefore depends on the value's own glyphs, which is the property nobody should have to reason about.

**The client already knows this is needed somewhere else.** `SearchColumn.PixelWidth` is `DisplayScale.Dots(BorderWidth) + CharacterWidths.DotsFor(_width)` with a comment saying the 12 dots are "the border and button the search box puts around its text". The aligned element is the site that does not do it.

## Why this is its own ticket, and not the grid one's second arm

The grid ticket's root cause was the arithmetic that turns a character count into dots, and that arithmetic is now right and tested. This is a different site and a different question: who owns the difference between a control's bounds and the area it draws text in. It is also not `bug-static-text-and-trigger-captions-are-cut`, which asked whether the layout hands an element far less than the size it asked for: measured 2026-12-09 through the running probe form, it does not, and that ticket is now the correction of its own record. Here the element asks for the wrong size in the first place, and gets exactly what it asked for. The other element measured to ask for the wrong width is `bug-text-editor-asks-for-no-width`, which asks for none at all; read it alongside this one, since both land in the width members of `BaseElement.cs`'s descendants.

## What a reproduction pass has to establish

- **That the text really is clipped, not merely crowded.** The numbers above compare a control's client width with `Graphics.MeasureString`, which is how the grid and the labels draw; a `TextBox` is drawn by the native edit control through GDI instead, whose advances differ slightly and which scrolls horizontally rather than cutting a glyph in half. So settle what a user actually sees in each of the controls an `AlignedElement` wraps - a text box, a check box, a choice, a date box, a numeric box - rather than assuming the table transfers. A by-hand look is a legitimate route and one is owed anyway: `docs/contributing/running-the-samples.md` carries the procedure and now names the two columns the grid fix is waiting to be seen on.
- **Which controls have chrome, and how much.** `BorderedControl` is 2 dots a side at `Fixed3D` and the theme can change it, a lookup adds a button, a combo adds a drop-down arrow. A fix that hard-codes a number for all of them would be the same mistake in a new place; reading it from the live control (`Control.Width - Control.ClientSize.Width`, measured once beside the character widths) is the shape to weigh, along with where it belongs - in `GetControlNaturalWidth`, in `LayoutControl`, or in a helper both the aligned element and `SearchColumn` call.
- **Whether `GetControlMinWidth` and `GetControlMaxWidth` move with it.** The minimum is one average character's advance with no overhead and no chrome, so it is a floor below one whole character; the maximum is `DotsFor(_maxWidth)` with the same chrome missing. Decide all three together or say why not.
- **What it costs.** Every titled data control on every form grows again, by the chrome. The grid fix already widened forms by the layout overhead and recorded that in the migration notes; this would be a second, smaller step of the same kind, and the entry has to say so.

## The invariant worth pinning, not just the instance

The class is "a character count became a size without the chrome between that size and the text being accounted for" - it has now been met twice, once in the grid's cell padding (where it cancelled) and once here (where it does not). `CharacterWidthTest` in `tests/UI.Tests` pins the arithmetic half of it over a real `DBGrid`; what nothing pins is the step after it. A case that walks the `AlignedElement`-derived node types, gives each the width a document would declare, and asserts that the control's **client** area holds that many average characters would catch this instance and the next one, and is worth more than a case per element.

## Use cases

- A `textbox` with `width="10"` over a ten-character value shows all ten characters without the user having to scroll or resize.
- A derived form's edit control for a `Date` column, whose `Frontend.Width` tag declares ten characters, shows the whole date.
- A form that an author widened by hand to work around this can have the padding taken back out.
