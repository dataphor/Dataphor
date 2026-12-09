description: The architecture diagram at the front of the user guide is redrawn so that it shows only the parts of the product this release actually ships, and the nonsense placeholder words inside its little mock windows are replaced with real field names.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/images/dataphor-overall-simplified.svg, docs/users-guide/architectural-overview.md, docs/developers-guide/database-design-techniques.md
difficulty: medium
repro: verified
----
## What this is

`docs/images/dataphor-overall-simplified.svg` is the diagram at the top of `docs/users-guide/architectural-overview.md` - the first picture a reader of the user guide meets. It is the 3.x drawing, carried across byte for byte by the documentation conversion, and it draws a product that no longer exists. `docs-retire-removed-client-text` removed the retired browser clients from the running prose of the guides and deliberately left this file alone, so today the page's words and its picture disagree.

The fix stage reproduced every claim below by rendering the file, prototyped the whole change, and rendered the result. **The shape is decided: patch the existing drawing.** The two alternatives the original ticket left open were weighed and rejected - a redraw costs far more and throws away a drawing style nothing else in the repository can reproduce, and dropping the picture leaves a reader meeting a three-layer architecture for the first time with prose alone. The prototype shows the patch produces a clean result with no holes and no orphan fragments, so the cheap option is also the good one.

## How to see what you are doing

**You cannot do this ticket without looking at the rendered file.** Microsoft Edge renders it headless and is already on the machine:

```
msedge.exe --headless=new --disable-gpu --hide-scrollbars --window-size=1224,1300 --screenshot=<abs-path>/after.png file:///<abs-path>/wrap.html
```

where `wrap.html` is a one-line page holding `<img src="dataphor-overall-simplified.svg">` at a fixed width (pointing the renderer straight at the `.svg` also works but gives you no control of the scale). Render before you start and after each arm. Put the PNGs and the wrapper in your scratchpad directory, not in the repository.

One thing to know before measuring any text: the file names the font `MyriadPro-Regular` with **no generic fallback**, so every reader - and your renderer - sees whatever the browser substitutes, a serif in Edge. Any width you measure is the fallback's width, not the designer's. Leave slack.

## The file

49 KB of Adobe Illustrator SVG, `viewBox="0 0 612 792"`, CRLF, tabs, no byte-order mark - **preserve all three**. It is a flat list of shapes in draw order inside one `<g id="Layer_x0020_1">`, with `linearGradient` definitions interleaved immediately above the shapes that use them, and Illustrator `st*` classes in a `<style>` block at the top. There is no semantic grouping, so every element is addressed by its coordinates. Nothing is shared between the regions below: the prototype deleted all of them and the surviving drawing was unaffected, gradients and masks included.

Line numbers below are at commit `117cbb72` and **shift as you edit** - work from the bottom of the file upwards, or re-find each element by the text quoted beside it.

## Arm 1 - remove what 4.0 does not ship

Three things in the drawing are products this release does not have. The first is the one the ticket was filed for; the other two were found by rendering the file during the fix stage and are the same defect at the same site.

**The web browser client.** `docs/migration-notes.md` records the removal of both the ASP.NET web client and the Silverlight client. The drawing still has a **Web Client** box, a **Browser** window floating above it, a `<HTML></HTML><XML></XML>` label drawn as two gradient-faded fragments across a pair of gears, and two connecting arrows. Delete:

| Lines | What |
|---|---|
| 497-501 | the Web Client outer box, its grey header bar, the *Web Client* caption and the two `<HTML>`/`<XML>` text fragments |
| 503-525 | gradients `SVGID_16_`/`SVGID_17_` and the two gear paths |
| 526-593 | the whole Browser window, including gradients `SVGID_18_`/`SVGID_19_`, its own eight placeholder strings and the *Browser* caption |
| 594-631 | the two opacity masks and masked polygons that fade the `<HTML>`/`<XML>` text |
| 669-675 | the Web Client to Data Access Engine arrow, with gradient `SVGID_28_` |
| 685-691 | the Browser to Web Client arrow, with gradient `SVGID_30_` |

**A Visual Studio integration.** The *Custom Clients* box holds three vertical bars captioned **VS.NET**, **Dataphoria** and **...**. Nothing in this repository is a Visual Studio integration and no page under `docs/` mentions one. Delete lines 635-643 - gradient `SVGID_24_`, the `st80` bar polygon and the rotated caption group.

**Storage systems that are not supported.** The bottom row draws five cylinders - **Oracle**, **DB2**, **SQL Server**, **ISAM** and **...** - under a layer whose whole point is which databases the engine federates. This release supports Microsoft SQL Server and PostgreSQL; the Oracle and SAS device libraries are parked in `legacy/` and there is no DB2 or ISAM device at all. A reader takes this row literally, which makes it the most misleading thing in the picture. `bug-reference-prose-names-unshipped-devices` fixes the same claim in prose on other pages; this is the picture.

The cheap edit keeps three of the five slots rather than re-spacing anything. Slot centres are at x 110.2, 206.7, 303.2, 399.7 and 496.2:

- delete the Oracle cylinder (lines 107-117: top path, gradient `SVGID_1_`, body path, caption) and its arrow (lines 693-699, gradient `SVGID_31_`);
- delete the trailing *...* cylinder (lines 152-162, gradient `SVGID_5_`) and its arrow (lines 725-731, gradient `SVGID_35_`);
- relabel the DB2 cylinder (line 128) **PostgreSQL**, and the ISAM cylinder (line 151) **...**, moving its caption to `x 393.75, y 666.3955`.

Slots 2, 3 and 4 then hold PostgreSQL, SQL Server and *...*, centred at x 303.2 against the engine box's centre of 305.3. Nothing else moves.

**The PostgreSQL caption needs its own font size.** The other captions are `st8`, 19.423px; *PostgreSQL* at that size is roughly 90 units wide against a 59-wide cylinder. Measured in the fix stage's render: 13px overhangs the cylinder slightly, so add a class - `.st92{font-size:12px;}` before `</style>` on line 101 - and place it near `x 179.5, y 673`. **Render it and centre it by eye**; the exact x depends on the fallback font. A two-line *Postgre* / *SQL* split in the style of *SQL Server* was prototyped and looks like two words, so prefer the single smaller line.

## Arm 2 - replace the placeholder text

Inside the Windows Client's mock form, the eight `st6 st7 st59` text nodes read `alright`, `alright cool things`, `shellfish`, `fun fish`, `more fun`, `fish fry`, `food for me` and `me is hungry` - filler from whoever drew the diagram, published in the user guide. (The Browser window carries the same eight strings as `st73`; those go with arm 1.) Lines 475, 476, 479, 482, 489, 490, 491 and 494.

The form's shape, read off the surrounding polygons, is: a caption over a text box with a lookup button, a wider box to its right showing a looked-up value, two radio buttons, a caption over a text box, then a group box with a legend holding two more captioned text boxes. The set the fix stage rendered and checked fits every box:

| Was | Becomes |
|---|---|
| `alright` | `Customer` |
| `alright cool things` | `Smith, John` |
| `shellfish` | `Retail` |
| `fun fish` | `Wholesale` |
| `more fun` | `Phone` |
| `fish fry` | `Address` |
| `food for me` | `Street` |
| `me is hungry` | `City` |

Another set is fine if you prefer one drawn from the guide's own tutorial, as long as each string still fits its box at the rendered size - the widest box is 56 units and the font is 5.4782px.

## Arm 3 - close the hole and crop

Removing the Web Client box leaves a 238-unit gap in the middle of the client row, and removing the Browser leaves the top third of the drawing empty. Both were rendered; both need closing.

**The client row.** Widen the Windows Client box to where the Web Client box used to end, so the row still spans the Data Access Engine box below it, which is the visual logic of the whole diagram:

- line 104, the outer box: right edge `254.1` becomes `485.4` (both occurrences in the `points` list). The gap to the Custom Clients box at x 492.7 is then 7.3 units, which is the gutter the drawing already used between Windows Client and Web Client;
- line 495, the grey header bar: the same two edges;
- line 496, the *Windows Client* caption: `x 72.1826` becomes `187.8326`, re-centring it on the widened box;
- lines 430-494, the mock form, and lines 666-667, the Windows Client down arrow: wrap each run in `<g transform="translate(115.65,0)">` ... `</g>`. The `userSpaceOnUse` gradients inside move with their shapes - confirmed in the prototype render.

The alternative - leaving both boxes at their current size and centring the pair under the engine box - was prototyped and rejected: it leaves the presentation row visibly narrower than every other row and reads as though something is missing.

The widened box is airy, with a small mock form in a lot of white. If it bothers you when you look at it, scaling the form group up (`translate(...) scale(1.2)` or so, with the translate re-derived) is a legitimate finish; judge it from the render, and leave it alone if the scaled strokes look coarse.

**The Custom Clients bars.** With the VS.NET bar gone the two survivors sit against the right of their box. Wrap lines 649-659 in `<g transform="translate(-14.1,0)">` ... `</g>`, which gives them equal margins inside the 492.7-579.5 box.

**The viewBox.** With the Browser gone the topmost element is the Custom Clients box at y 175.6 and the lowest is the cylinders at about y 696. Change line 6 from `viewBox="0 0 612 792"` to `viewBox="0 120 612 631"`: that keeps the drawing's original top margin of about 55 units, trims the bottom to match, and makes the picture noticeably larger on the page at the same width. The white background `<rect>` still covers the visible area. Nothing else in the file uses absolute page coordinates.

## Arm 4 - the alt text

`docs/users-guide/architectural-overview.md` line 9 embeds this diagram as `![Dataphor Logo](../images/dataphor-overall-simplified.svg)`. It is not a logo, and a reader using a screen reader is told nothing about the picture you just redrew. Replace it with a short description of what the diagram shows - the three layers, the clients above and the databases below.

The same wrong alt text is on one other image: `docs/developers-guide/database-design-techniques.md` line 27 calls `modeling-notation-diagram.svg` a logo too. Fix both; the converter evidently reused each page's lead-image alt text. The other four `![Dataphor Logo]` uses in `docs/` really are the logo and are correct.

## Scope notes

- **The other eight SVGs are clean.** The fix stage swept every text node in `docs/images/*.svg`: the other eight are schema diagrams and contain only real table and column names. Nothing to do, and no need to repeat the sweep.
- **No migration note.** Nothing an application, a deployment script or a C# extension can observe changes here, so `tools/docs-migration-notes` has nothing to check.
- **No new test, deliberately.** The reproduction of "a picture contains the wrong words" is a render and a look, which is what this ticket is. A grep guard over the SVG's text nodes would pin a constant; a check that no image names a removed product needs a hand-maintained list of removed product names and would fire on eight files that have no product names in them at all. Both cost more than they catch. The gates that exist are unaffected, but run the link checker anyway - the image link's target is unchanged and you want to see that.
- **One defect met and left alone.** The same page says "The Dataphor product is built using the Microsoft .NET Framework", and twice more in the same paragraph. It is wrong - this release is .NET 10 - but it is not local: `.NET Framework` appears 14 times across 7 pages of the two guides (`grep -rc "\.NET Framework" docs/users-guide/*.md docs/developers-guide/*.md`, measured 2026-12-08). Fixing one page and leaving six is exactly the inconsistency `docs-retire-removed-client-text`'s review warned about, so it is filed separately as `bug-guides-describe-dot-net-framework` and left out of this ticket.
- **Raster images are not surveyed.** `docs/images/` holds 88 non-SVG files; whether any screenshot shows a removed component is unknown, and unanswerable by patching.

## TODO

- Render the file as it stands and keep the image to compare against.
- Delete the Web Client box, the Browser window, the gears, the `<HTML>`/`<XML>` fragments and their masks, and the two arrows. Render; confirm no fragments are left behind.
- Delete the VS.NET bar and re-centre the two Custom Clients bars that remain.
- Delete the Oracle and trailing *...* cylinders and their arrows; relabel DB2 to PostgreSQL with the new smaller class and ISAM to *...*; render and centre the PostgreSQL caption by eye.
- Replace the eight placeholder strings in the Windows Client mock form.
- Widen the Windows Client box and header, re-centre its caption, and wrap the mock form and its arrow in the translate.
- Crop the viewBox and render at the size the page will show it; check that nothing is clipped at any edge.
- Confirm the file is still CRLF, tab-indented and free of a byte-order mark.
- Fix the alt text on `architectural-overview.md` and `database-design-techniques.md`.
- Run `python tools/docs-link-check/check_links.py docs --pending tools/docs-convert/legacy-links.tsv` and compare the totals with the run recorded in `tickets/complete/23-docs-retire-removed-client-text.md`.
- Delete anything you rendered. In the handoff, describe the finished picture in words - what each row now shows - so the reviewer knows what to expect before they render it, and say whether you scaled the mock form.
