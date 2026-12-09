description: The architecture diagram at the front of the user guide now shows only the parts of the product this release ships, the nonsense placeholder words inside its mock windows have been replaced with real field names, and the wrong alt text on it and on one other diagram has been corrected.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/images/dataphor-overall-simplified.svg, docs/users-guide/architectural-overview.md, docs/developers-guide/database-design-techniques.md
----
## What landed

All four arms of the fix ticket, as specified. Three files changed, no code, no test.

**You cannot review this without rendering the file.** Microsoft Edge does it headless and is on the machine:

```
msedge.exe --headless=new --disable-gpu --hide-scrollbars --window-size=1240,1300 --screenshot=<abs>\after.png file:///<abs>/wrap.html
```

where `wrap.html` is one line - `<body style="margin:0;background:#fff"><img src="dataphor-overall-simplified.svg" style="width:1200px">` - with a copy of the SVG beside it in your scratchpad. To see the old picture, render `git show HEAD:docs/images/dataphor-overall-simplified.svg` the same way (it is 612x792, so give that one a taller window: 1240x1620).

## What the finished picture shows

Three rows, as before, and nothing between them has moved.

**Top row, the presentation layer.** Two boxes instead of three. *Windows Client* now spans the full width the Windows Client and Web Client boxes used to share (x 30.7 to 485.4), with its grey header bar widened to match and its caption re-centred on the new box. Inside it are the same two overlapping mock windows as before, shifted right by 115.65 units so they keep the position they had relative to the box's centre. *Custom Clients* (x 492.7 to 579.5) is unchanged except that it holds two vertical bars rather than three - *Dataphoria* and an ellipsis - shifted left by 14.15 so the surviving pair is centred in the box. The gutter between the two boxes is 7.3 units, the same gutter the drawing already used between Windows Client and Web Client.

**Middle row.** The *Data Access Engine* box and everything inside it, untouched.

**Bottom row, the physical layer.** Three cylinders instead of five, standing in slots 2, 3 and 4 of the original five positions (centres x 206.7, 303.2, 399.7): **PostgreSQL**, **SQL Server**, and an ellipsis. One arrow from each up into the engine. Nothing was re-spaced; the three sit around x 303.2 against the engine box's centre of 305.3.

**Inside the mock form**, in place of the eight filler strings: a *Customer* caption over a text box with a lookup button, *Smith, John* in the wider box beside it, *Retail* and *Wholesale* radio buttons, a *Phone* caption over a text box, and an *Address* group box holding *Street* and *City* captions over their own text boxes. Every string fits its box with room to spare at the rendered size.

**Gone:** the Web Client box, its header, caption and the two gears; the `<HTML>`/`<XML>` text drawn as two gradient-faded fragments and the two opacity masks that faded them; the floating Browser window, which carried its own copy of the same eight filler strings; the VS.NET bar and its rotated caption; the Oracle and trailing-ellipsis cylinders; and the four arrows that served the deleted parts.

**The crop.** `viewBox` is now `0 120 612 631`. Measured with `getBBox` on the whole drawing group after the edit, the ink spans x 30.7 to 579.6 and y 175.6 to 696.1, so the margins are 30.7 left, 32.4 right, 55.6 top and 54.9 bottom - nothing is clipped at any edge, and the top and bottom margins match to within a unit.

## The mock form is not scaled

The fix ticket offered scaling the form group up as an optional finish if the widened box looked too airy. It does not pay: the box's inner area is 133.9 units tall (header bottom 234 to box bottom 367.9) and the form is already 100.6 of them, so the current margins are 16.6 above and 16.7 below. A 1.2x scale would take the form to 120.7 units and leave 6.6 on each side, which reads as cramped rather than generous, and larger factors overflow. The airiness is horizontal only, and that is inherent in a box that now spans the engine's width. Left at 1:1.

## Four things done that the ticket did not list

Each is small, each is visible in the diff, and none of them changes the picture - the render is byte-identical to the render taken before them.

- **The 25 CSS rules the deletions orphaned are gone.** `.st64`, `.st66` and friends were `fill:url(#SVGID_16_)`-style rules naming gradients that this ticket deleted. They were inert (no element carried them) but they are exactly the dangling fragment a later reader trips over. Removed mechanically from a proof, and the stylesheet is now closed in both directions: every class defined is used, every class used is defined, every `url(#...)` resolves, every definition is referenced. Classes are not renumbered - Illustrator's numbering has no meaning and renumbering would churn the whole file.
- **The PostgreSQL caption is anchored, not hard-positioned.** The new `.st92` is `{font-size:11px;text-anchor:middle;}` and the text sits at the cylinder's centre (x 206.7), so it stays centred whatever font the reader's browser substitutes. Every other caption in the file is hard-positioned, which is fine while none of them nearly fills its shape; this one does. 11px rather than the ticket's suggested 12px because 12px measures 60.34 units wide in Edge's substitute against a 58.9-unit cylinder - it still overhangs. At 11px the ink measures 55.06 wide and sits inside with 1.6 and 2.3 units of slack.
- **`enable-background` realigned.** The `<svg>` element's `style` attribute restated the old page box as `new 0 0 612 792`. The property is a dead SVG 1.1 filter property that no browser implements, so this changes nothing; it is now `new 0 120 612 631` so it does not contradict the `viewBox` one line above it.
- **A `NOTE:` tripwire in the style block**, beside the font rule, recording that `MyriadPro-Regular` is named with no generic fallback, that every caption's width is therefore the reader's substitute's, and that a caption which has to be lengthened should be anchored rather than measured in one browser. This is the hazard the ticket's own "leave slack" warning describes; it had no home in the file before.

The white backing `<rect class="st0" width="612" height="792"/>` is deliberately left at the old page size - it still covers the cropped view, and an oversized backing stays correct if the crop is ever changed again.

## The alt text

`docs/users-guide/architectural-overview.md` and `docs/developers-guide/database-design-techniques.md` both called their lead diagram "Dataphor Logo". Both now carry a description of what the picture actually shows - the three layers for the first, and the four table boxes, the asterisks that mark key columns and the directed reference lines for the second, which was read off a render of `modeling-notation-diagram.svg` rather than guessed. The four remaining `![Dataphor Logo]` uses under `docs/` all point at `dataphor-logo.png` and are correct.

## Validation run

```
dotnet build Dataphor.slnx
    204 Warning(s)   0 Error(s)      (45 s; all 204 pre-existing - this diff has no C#)

python tools/docs-link-check/check_links.py docs
556 files scanned, 4189 links checked, 0 errors, 0 pending, 18 external

python tools/docs-size-check/check_size.py
48 files checked, 0 over the limit, 0 excepted

python -m unittest discover -s tools/docs-size-check
Ran 9 tests ... OK

python tools/docs-migration-notes/check_notes.py
287 entries on 24 pages, 0 errors
```

**The ticket's link-check command was stale and I ran a different one.** It said to pass `--pending tools/docs-convert/legacy-links.tsv` and to compare the totals with `tickets/complete/23-docs-retire-removed-client-text.md` (90 files, 1079 links, 203 pending). That file and the whole `tools/docs-convert/` directory were deleted by `docs-remove-old-sources`, and the checker exits with a usage error if you pass it; `.github/workflows/docs.yml` dropped the argument at the same time. I ran what CI runs. The totals are far larger than the 23-ticket's because the reference conversion landed in between, and `pending` is 0 because there is no pending list any more; the number that carries across is **0 errors**. No tracked file still instructs anyone to pass that argument, so there is nothing to fix - only the ticket text was stale.

**No targeted tests, and none were cut.** The diff contains no `.cs`, `.d4`, `.d4l` or project file; no test project reads `docs/images` (checked); and the ticket's reasoning for adding none still holds - the reproduction of "a picture contains the wrong words" is a render and a look, a grep guard over the SVG's text nodes would pin a constant, and a "no image names a removed product" check needs a hand-maintained list of product names and would fire on eight files that contain none. The gates that do cover this are the four scripts above. `dotnet build` was run even though no project in `Dataphor.slnx` consumes `docs/`: the only consumer is `installer/image/InstallImage.csproj`, which is outside the solution and takes the folder by glob, so a page or image added there reaches the install image with no project change.

## What to look at

- **Render it.** Everything above is a claim about a picture. The one judgement call that is genuinely aesthetic is the wide Windows Client box with a small form in it; the alternative (leave both boxes their old size and centre the pair) was prototyped and rejected by the fix stage for leaving the presentation row visibly narrower than every other row.
- **The substituted font.** I judged this in Edge only, which substitutes a serif for `MyriadPro-Regular`. Widths in Firefox, in Chrome on another machine, or on a machine that has Myriad Pro will differ. The PostgreSQL caption is anchored so it stays centred, and it has slack on both sides in the widest substitute I could get; the rest of the captions are hard-positioned, which is how the file has always been.
- **The three cylinders sit in slots 2, 3 and 4**, so the row is not symmetric about the five original positions - deliberate, and the reason nothing had to be re-spaced. Their centre is 2.1 units left of the engine box's centre, which is about 4 pixels at a 1200-pixel render.
- **The 25 deleted CSS rules** are the one piece of the diff that is not in the ticket's TODO. The proof that each was unreferenced is reproducible: parse the `<style>` block for `.stNN{...}`, collect every token of every `class="..."` in the body, and difference them.

## Carried forward, unchanged

- **Raster images are not surveyed.** `docs/images/` holds 88 non-SVG files and whether any screenshot shows a removed component is still unknown. Out of scope here and not answerable by patching an SVG.
- **The other eight SVGs are clean** - the fix stage swept every text node in them and found only real table and column names. I did not repeat the sweep.
- **No migration note**, correctly: nothing an application, a deployment script or a C# extension can observe changes.
- **`.NET Framework` in the guides' prose** is wrong on this page and six others and is filed separately as `bug-guides-describe-dot-net-framework` (`tickets/backlog/`). Still out of scope, still untouched.
- **`bug-reference-prose-names-unshipped-devices`** (`tickets/fix/`) fixes the unsupported-device claim in prose on other pages. This ticket fixed the picture; the two do not share a file.
