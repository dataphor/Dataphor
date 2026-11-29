description: Three explanatory paragraphs in the connection alias editor have their last line cut off, because the boxes they sit in were drawn for a font the product stopped using years ago.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Forms/EditAliasForm.cs, tests/UI.Tests/WindowsFormConstructionTest.cs
repro: verified
severity: cosmetic
likelihood: normal-use
tradeoffs: Three labels in one dialog, each losing part of a sentence a reader can still get the sense of, against touching hand-laid-out coordinates that nothing else has needed to touch - a maintainer may well decide a cut descender is cheaper than the risk.
----
# Three captions in the alias editor are cut off

## What a user sees

The connection alias editor - **Add** on the client's connection form - explains each kind of alias in a paragraph of small print above the fields. Three of those paragraphs are taller than the space they are given, so the bottom of the last line is sliced off: one loses a line and a half outright, two lose the descenders of their final line (the tails of *g*, *p*, *y*). The text is still readable enough to get the sense of, which is presumably why nobody has reported it.

## Why

These dialogs are laid out by absolute pixel coordinates, and those coordinates were drawn against 8-point MS Sans Serif, the Windows Forms default of the era. The product has drawn them in 9-point Segoe UI for many years - a taller font - so a paragraph that wrapped to four lines when the coordinates were chosen now wraps to five, and the box was never made taller to match. The same cause is behind every other caption in these dialogs that looks tight; these three are the ones that actually overflow.

Measured 2026-11-29 at 96 dots per inch, with the text wrapped to the width each label has:

| Label | Box | Text needs | Short by |
|---|---|---|---|
| the host-and-instance paragraph | 276 x 57 | 262 x 75 | 18 |
| the endpoint-configuration paragraph | 276 x 57 | 275 x 60 | 3 |
| the in-process heading | 278 x 28 | 265 x 30 | 2 |

**This predates the display-resolution work and is not caused by it.** `ui-client-dpi-mode` gave these dialogs a scaling baseline so that they grow with the screen; the shortfall grows in proportion and is neither better nor worse relatively. The three are recorded in `WindowsFormConstructionTest`'s `_captionsNarrowerThanTheirText`, asserted both ways, so a fix here fails that test until the list is shortened - which is the intended way to notice.

## What "fixed" means

Each of the three boxes is tall enough for the text it holds, in the font the product actually draws, with the fields below it moved down to make room and the dialog's own height adjusted. The test's recorded list loses those entries in the same change.

The alternative worth weighing first: there is no reason these three have to be fixed-size labels at all. A label that sizes itself to its text needs no coordinate chosen for a font, and would stay right through any later font or resolution change. That makes the surrounding layout move, which is the work.
