description: On a screen set above 100 %, two small dialogs in the form designer come out too small for what is in them: one has the edge of its OK and Cancel buttons shaved off, and the other puts both buttons below the bottom of the dialog, where a user cannot click them without dragging it bigger.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/DAE.Client.Controls/Design/AdornExpressionDesigner.cs
repro: verified
severity: edge-case
likelihood: normal-use
tradeoffs: Two rarely-opened design-time dialogs, on a display above 100 %, against either changing how big they are on an ordinary display or redefining the meaning of two published constants; the metadata dialog is still usable once a user drags it bigger, so a maintainer may decide the price is not worth it and leave both as they are.
----
# Two design-time dialogs are a little too small on a high-resolution display

## What a user sees

The development environment's property grid opens a **Tag Editor** dialog (`NameValueEdit`) and a **Metadata Edit** dialog (`MetaDataEditForm`). On a display scaled above 100 % both come out slightly smaller than the rest of their contents was scaled for. Measured on a 200 % display: the tag editor's OK and Cancel buttons end two dots past the right edge of the area the dialog can draw in, so the right-hand border line of each button is clipped. The captions are not clipped and nothing else overhangs. The metadata dialog has the same cause and is worse: its OK and Cancel buttons are below the bottom edge of the area it can draw in, so a user has to drag the dialog bigger before either can be clicked, and two of its captions are cut off for a second reason. The section added by this ticket's review has both sets of numbers.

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
- **Assign `ClientSize` with the drawable area these windows have at 100 %** (284 by 161, and 307 by 261 for the metadata dialog), which is exactly the identity at 100 % and correct at every scaling. It costs a pair of derived numbers that no longer obviously relate to the published constants, so each needs a comment saying where it came from.
- **Lay the two dialogs out with the framework** instead of absolute coordinates, which removes the question rather than answering it, and is the most work.

The third is also what would settle the rest of these dialogs' layout; see `bug-collection-browse-dialogs-show-no-columns` for the other defect found in this folder.

## What the review of `ui-dataphoria-dpi-mode` added (2026-11-30)

Both dialogs are now measured, and the metadata dialog is the worse of the two rather than the similar one. It can be constructed after all - `new MetaDataEditForm(new MetaData())` - so the "has not been measured" sentence above is out of date. Measured by building both dialogs against the built control library twice in one run, once resolution-unaware and once system-aware on a 200 % display:

| | drawable area at 100 % | drawable area at 200 % | wanted at 200 % |
|---|---|---|---|
| `NameValueEdit` | 284 x 161 | 548 x 258 | 568 x 322 |
| `MetaDataEditForm` | 307 x 261 | 594 x 458 | 614 x 522 |

At 100 % neither has anything outside its drawable area and no caption is cut off. At 200 % the tag editor is as described above - two buttons running to 550 in a 548-wide area. The metadata dialog is not: its group box runs to 614 in a 594-wide area, **and its OK and Cancel buttons sit at y 468 to 514 in an area 458 tall, so both are below the bottom edge entirely.** Nothing brings them back on their own - the form has no `AcceptButton` or `CancelButton`, so Enter and Escape do nothing either - but the window is sizable and both buttons are anchored bottom-right, so dragging the dialog bigger pulls them into view. That is the difference between this and a shaved border, and it is why this ticket's severity went from cosmetic to edge-case.

## Second arm: two captions in the metadata dialog are cut off, for a different reason

At the same site and in the same constructor, `_labelComment.Height = 15` and `_labelTags.Height = 15` fix the height of a single line of text. The scaling pass doubles those to 30 at 200 %, while the font the line has to hold grows to 32, so **the "Comment" and "Tags" captions are cut off at 200 % and fit at 100 %** (measured the same day; the text needs 32 dots of height and has 30).

This is not the outer-`Size` question and is not fixed by answering it, but it is two statements away in the same constructor and would be weighed and fixed in the same sitting, which is why it is an arm here rather than a ticket of its own. Dropping the two assignments lets each label size itself, which is the obvious fix and moves both captions at 100 % as well - the same rule this ticket is already up against. A `NOTE:` at `_labelComment` records it.

## What is already verified, so a fix has a target

The other fourteen forms in `src/windows/DAE.Client.Controls/Design/` were measured in the same two runs and have nothing outside their drawable area and no cut-off caption at either resolution, and every one of them has the same geometry at 100 % as before the baselines landed. So these two dialogs are the whole of the problem in that folder, and "nothing moved at 100 %" is measured rather than assumed.
