description: On a screen set above 100 %, two small dialogs in the form designer come out a little too small for what is in them, so the right edge of their OK and Cancel buttons is shaved off.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs
repro: verified
severity: cosmetic
likelihood: normal-use
tradeoffs: Two dots of a button's border on two rarely-opened design-time dialogs, against either changing how big those dialogs are on an ordinary display or redefining the meaning of two published constants - a maintainer may well decide neither price is worth it and keep the shaved border.
----
# Two design-time dialogs are a little too small on a high-resolution display

## What a user sees

The development environment's property grid opens a **Tag Editor** dialog (`NameValueEdit`) and a **Metadata Edit** dialog (`MetaDataEditForm`). On a display scaled above 100 % both come out slightly smaller than the rest of their contents was scaled for. Measured on a 200 % display: the tag editor's OK and Cancel buttons end two dots past the right edge of the area the dialog can draw in, so the right-hand border line of each button is clipped. The captions are not clipped and nothing else overhangs; the metadata dialog has the same cause and a similar shortfall, and has not been measured because it cannot be constructed without a `MetaData` to edit.

## Why

These two dialogs are hand-written constructors that place every child at an absolute `Left` and `Top` and then set the window's size with `Size = new Size(TagFormWidth, TagFormHeight)`. `ui-dataphoria-dpi-mode` gave each a 96-by-96 `AutoScaleMode.Dpi` baseline, so the form scales itself when the program draws at a higher resolution, and every child does come out at exactly twice its 100 % position and size.

The form itself does not, because **`Size` is an outer size and includes the non-client chrome - the window border and the caption bar - which Windows has already sized for the display by the time the constructor runs.** So the same number means a smaller drawable area at a higher resolution, and that smaller area is what the scaling pass doubles. Measured 2026-11-30, `NameValueEdit` at `Size` 300 by 200:

| | drawable area at 100 % | drawable area at 200 % | wanted at 200 % |
|---|---|---|---|
| before the baseline | 284 x 161 | 274 x 129 | - |
| after the baseline | 284 x 161 | 548 x 258 | 568 x 322 |

Twenty dots of the shortfall are across, and the two buttons run from 400 to 550 in a 548-wide area. The height shortfall of 64 costs nothing: the lowest child ends well above the bottom.

The one site that has to change is each dialog's size assignment. There is no portable way to recover the non-client chrome *at 96 dots per inch* at run time, so converting the number is not an option; the fix is to say what the dialog's drawable area should be instead of what its window should be.

## Why it was not fixed where it was found

`src/windows/DAE.Client.Controls/` is shared with the Windows client, and the rule for anything done in that folder is that it must change nothing in a program that is not resolution-aware - which is what makes the client's recorded geometry at 100 % a statement about the code. Assigning `ClientSize = new Size(TagFormWidth, TagFormHeight)` fixes the scaling and makes each dialog 16 dots wider and 39 taller at 100 %, which breaks that rule. The decision is recorded as an accepted tradeoff at `NameValueEdit`'s own site and on `docs/architecture/high-resolution.md`.

## What "fixed" means

Both dialogs' drawable area comes out at exactly twice its 100 % value on a 200 % display, with nothing outside it, and nothing about them moves at 100 %. The options, in the order they are worth weighing:

- **Accept a bigger dialog at 100 %** and assign `ClientSize`. Simplest, and the two published constants `TagFormWidth` and `TagFormHeight` keep their names and values while quietly changing meaning from "the window" to "the area inside it". Someone has to decide that a slightly roomier dialog at 100 % is acceptable.
- **Assign `ClientSize` with the drawable area these windows have at 100 %** (284 by 161 and the metadata dialog's equivalent), which is exactly the identity at 100 % and correct at every scaling. It costs a pair of derived numbers that no longer obviously relate to the published constants, so each needs a comment saying where it came from.
- **Lay the two dialogs out with the framework** instead of absolute coordinates, which removes the question rather than answering it, and is the most work.

The third is also what would settle the rest of these dialogs' layout; see `bug-collection-browse-dialogs-show-no-columns` for the other defect found in this folder.
