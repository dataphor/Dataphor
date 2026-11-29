description: In a data grid, a column that was asked to be N characters wide shows only about N-1, so four-digit years and ten-character dates lose their last character.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Grid.cs, src/windows/Frontend.Client.Windows/Element.cs, src/windows/DAE.Client.Controls/DBGrid.cs
repro: verified
severity: cosmetic
likelihood: normal-use
tradeoffs: It is not a regression - the same arithmetic gives the same answer on the font the client actually uses, so every release has done this - and widening columns changes the layout of every form anyone has ever designed, which a maintainer may well think worse than a clipped year.
----
# A grid column asked for N characters is narrower than N characters of its own text

Seen on screen in `35.1-ui-samples-run-applications`, 2026-11-29, driving `Sample.Rental` in the Windows client. In the movie browse the Year column shows `199` where the value is `1999`, and in the account browse the JoinedOn column shows `11/29/202` where the value is `11/29/2026`. The same value shown in a text box on the edit form of the same row is complete, so nothing is wrong with the data or with the general text drawing: it is the grid column's width.

## What was measured

A form document says how wide a column should be in **characters** - `Movie.Year` carries `Frontend.Width = "4"`. The client turns that into pixels in `GridColumn.GetPixelWidth` as `characters x (the average width of one character)`, where the average is `Element.GetAverageCharPixelWidth`: the width of the 62-character string `A..Za..z0..9` divided by 62, truncated to a whole number. The grid then draws the cell text inside that width *minus* its cell padding, two pixels at each side.

Measured on the font the client runs with (Microsoft Sans Serif 8.25 point, which is what `Control.DefaultFont` answers on this machine on .NET 10):

| Quantity | Pixels |
|---|---|
| average character, over those 62 characters | 7 (`(int)(MeasureString("A..Za..z0..9").Width / 62)`, which truncates) |
| the string `1999` | 29 |
| the column for `Frontend.Width = "4"` | 30 (the larger of 4 x 7 and the 28-pixel title plus 2) |
| what is left for the text after the cell padding | 26 |

So the text needs 29 pixels and gets 26. The two reasons compound: digits are wider than the average character in this set (the average is dragged down by `i`, `l`, `j`, `f`, `t`), and the padding is taken out of the width rather than added to it.

**This is not something the port changed.** The same arithmetic on the same font gives the same answer, so a column declared four characters wide has been too narrow for `1999` for as long as this code has existed. It is recorded now because a by-hand pass finally looked at it.

## A second arm: the same arithmetic clips other elements too, vertically as well

Added by `35.2-ui-windows-client-runs`, 2026-11-29, which met the same class on a probe form rather than in a grid. It is one ticket because it is one decision: whether an element's natural size is allowed to be computed from an average character instead of from the text it must hold.

Measured on `tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd`, same machine and same font as above:

- A `statictext` holding "Nothing has run yet." was laid out **11 pixels high** for a font whose `Height` is 13, so the text was cut across the middle. `StaticText.SetLabelText` measures with `Graphics.MeasureString(text, font, maxWidth)` where `maxWidth` is `averageCharacter x Width`, and takes the measured size as the label's; the same average that is too small horizontally makes the string wrap differently from how it draws, and the height that comes back is wrong with it.
- Trigger captions were cut: "Assign Grid Menus" drew as "Assign Gri" in a button 64 pixels wide.

The samples mostly escape this because their text sits in titled boxes and groups that size themselves differently; a form built mostly of bare `statictext` and `trigger` elements does not. Whatever a fix does for grid columns should be the same answer here, so that one form does not get two sizing rules.

## What a fix has to decide

Whichever way it goes, every form in every application changes width, so this is a decision rather than a repair:

- Add the cell padding to the computed width rather than letting it eat into the text, so that N characters of *average* text fits. Cheapest, and still clips digits.
- Measure a representative string of the column's own type instead of using one average for every column - digits for an Integer, the widest month name for a Date. Fits the common cases and costs a measurement per column.
- Leave the arithmetic and let the grid elide with an ellipsis rather than cutting mid-character, so at least the clipping is legible as clipping.

A fix should also say what happens to a column whose declared width is already generous, because making every column wider by a few pixels moves every form's natural size.

## Use cases

- A browse form over a table with an Integer year column declared four characters wide shows all four digits.
- A date column with the default width shows the whole date.
- A column whose declared width is comfortably larger than its content does not visibly change.

## The measurements above predate the display-resolution change

They were taken with the client still drawn at 96 dots per inch and stretched by Windows. `ui-client-dpi-mode` has since made it draw at the display's real resolution, so on a display scaled above 100 % the same shortfall is a smaller fraction of a character: the cause is a truncation that throws away up to one dot per character, and there are twice as many dots per character at 200 %. The defect and its arithmetic are unchanged and nothing moved at 100 % - but anyone re-measuring or re-screenshotting this should say which scaling they were at.
