description: The architecture picture at the front of the user guide no longer shows products the release does not ship, the nonsense placeholder words inside its mock windows are now real field names, and the images on three guide pages carry a description of what they show instead of a wrong or empty label.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/images/dataphor-overall-simplified.svg, docs/users-guide/architectural-overview.md, docs/developers-guide/database-design-techniques.md, docs/users-guide/dataphor-service.md
repro: verified
----
## What landed

Four arms of the fix ticket, in one drawing and two guide pages, plus one thing review found in a third.

**The overview drawing shows only what the release ships.** The presentation row had three boxes; it now has two. The *Web Client* box went, with its header, caption, two gears and the `<HTML>`/`<XML>` fragments drawn behind them, together with the floating *Browser* window that hung above the row and the two opacity masks that faded the fragments. *Windows Client* was widened to span the width the two boxes used to share and its mock form was shifted to stay centred in it. In the *Custom Clients* column the *VS.NET* bar went and the surviving pair, *Dataphoria* and an ellipsis, was shifted to re-centre. In the storage row the *Oracle* and *ISAM* cylinders went and the trailing ellipsis moved up into the gap, so the row now reads **PostgreSQL**, **SQL Server**, ellipsis; the four arrows that served the deleted parts went with them. The page crop was tightened from the old letter-size page to the ink that is left.

**The mock form inside the Windows Client box says something.** Eight filler strings - *alright cool things*, *fun fish*, *shellfish*, *me is hungry* and the rest - are now a *Customer* lookup with *Smith, John* beside it, *Retail* and *Wholesale* radio buttons, a *Phone* box, and an *Address* group holding *Street* and *City*.

**Three guide pages describe their images.** `docs/users-guide/architectural-overview.md` and `docs/developers-guide/database-design-techniques.md` both labelled their lead diagram *Dataphor Logo*; each now carries a description of what the picture actually shows. Review found the same defect in a third form on `docs/users-guide/dataphor-service.md` and fixed it - see below.

The implement stage's handoff is `ticket(implement): bug-overview-diagram-shows-removed-client`. It is unusually complete and every measurement in it that review re-took came back the same.

## Review findings

The implement diff was read first, before its handoff. Every claim about the picture was checked by rendering it: the committed file and its parent through headless Edge at 1200px wide, plus a 4x crop of the mock form and a three-way crop of the storage row at competing caption sizes. Geometry was checked by measuring `getBBox` in the browser rather than by reading coordinates, and the stylesheet by parsing it.

### Checked and sound

- **The crop clips nothing and is balanced.** Measured in the browser, the drawing group spans x 30.70 to 579.60 and y 175.60 to 696.10 against a `viewBox` of `0 120 612 631` - margins of 30.7 left, 32.4 right, 55.6 top, 54.9 bottom. The handoff's figures to the tenth of a unit.
- **Nothing is left over.** Every class the stylesheet defines is used, every class used is defined, every `url(#...)` reference resolves and no gradient, filter or mask definition is unreferenced - checked by parsing the `<style>` block and the body rather than by eye. The file is well-formed XML.
- **The three `translate()` wrappers do what they claim, gradients included.** The Windows Client form and its arrow are shifted +115.65 and the Custom Clients bars -14.15. Each wrapped shape fills from a `userSpaceOnUse` gradient, which resolves in the user space of the element that references it and so travels with the group; the render confirms no gradient slid off its shape. Measured centres: the form's old box centre 142.4 plus 115.65 is 258.05, exactly the new box's centre; the Custom Clients bars span 512.45 to 559.75 against a box centre of 536.1.
- **The row that was not re-spaced lines up anyway.** The three cylinders stand in slots 2, 3 and 4 of the original five, centred at 303.2 against an engine box centre of 305.3 - 2.1 units, about four pixels at a 1200px render, and invisible.
- **Every string in the drawing is a real one.** All 40 text nodes read out: the device names, the form's field names, *Data Access Engine*, *Windows Client*, *Custom Clients*, *Dataphoria*, the binary digits and `SELECT A FROM B WHERE...` in the engine illustration. No filler survives. The same sweep over the other eight SVGs under `docs/images/` finds nothing naming a retired product, which is the fix stage's claim re-taken rather than trusted.
- **The mock form reads correctly at 4x.** Every caption sits inside its control, *Smith, John* inside its box, *Address* inside the gap in its group-box frame, and *Retail* is the selected radio button.
- **The new alt text is accurate.** The architecture description was checked against the render; the modeling-notation description was checked against a render of `modeling-notation-diagram.svg`, and its four box names, the asterisks on key columns and the directed lines with one arrow head per column are all there.
- **Source hygiene.** The committed blobs are line-feed-only before and after, as they were; no byte-order mark appeared; the drawing's tabs are intact. The working tree shows carriage returns in these files and in files this ticket never touched, which is this machine's `core.autocrlf`, not the commit.
- **No migration note, correctly.** Nothing an application, a deployment script or a C# extension can observe changes.
- **The surrounding prose is consistent.** `docs/users-guide/frontend-clients.md` already says the browser-hosted clients are gone and the Windows Client is the only one shipped, and the paragraph under the diagram names no removed product. The drawing was the last place that still showed one.
- **The gates.** `check_links.py` 556 files, 4189 links, 0 errors. `check_size.py` 48 files, 0 over the limit. `check_notes.py` 287 entries, 0 errors. Its nine unit tests pass. `dotnet build Dataphor.slnx` 0 errors, 204 warnings, all pre-existing - the diff contains no C#.

### Fixed in this pass

- **Three images on a third page carried `alt="image"`.** The fix ticket's arm was "wrong alt text", and the implement stage checked only the Markdown `![...]` form, so it reported the sweep clean. Three images written as raw HTML `<img>` in `docs/users-guide/dataphor-service.md` were not looked at, and all three said `alt="image"` - the same placeholder defect as *Dataphor Logo*, in a different syntax. It matters more here than it looks: the icons are the only thing distinguishing two rows of the troubleshooting table whose problem text is identical, *Dataphor clients cannot connect to the server*, so a reader who cannot see them was given two indistinguishable rows with different answers. Each now names the state its icon stands for - the service not installed, stopped, and running - checked against the three images.
- **The small PostgreSQL caption now records why it is small.** It is 11px where every other cylinder caption is 19.423px, which is visible and which the handoff explained as a width measurement without saying it had weighed the size difference. Review re-took the measurement and rendered the alternatives: at 13px the caption is 64.6 units against a 58.9-unit cylinder body and already crosses the outline on both sides, at 14px it clearly overhangs, and at 11px it sits inside with slack. The caption cannot be shortened, wrapped or anchored out of the problem; 11px is forced unless the cylinders are redrawn. An accepted-tradeoff `NOTE:` beside the rule now carries the measurements, what was weighed against what, and the condition to revisit it.

### Checked and deliberately left alone

- **The wide Windows Client box with a small form in it.** This is the one genuinely aesthetic call in the change and the handoff flagged it. Rendered, the box reads as roomy rather than wrong, and the alternative the fix stage rejected - leaving both boxes their old width and centring the pair - leaves the presentation row visibly narrower than the two rows under it. The handoff's arithmetic against scaling the form up also holds: the box's inner height is 133.9 units and the form already occupies 100.6 of them, so a 1.2x scale would cut the margins from about 16.6 to 6.6 and read as cramped. Left as committed.
- **The two long alt descriptions**, at 435 and 385 characters against a median of 21 across the 98 images under `docs/`. They are the only two over 120, which looks like an outlier until you notice the other 96 are screenshots with a caption-style label and these two are the only diagrams a reader has to be told the contents of. Markdown offers no long-description mechanism to move the text into, and trimming them would put back some of the defect this ticket fixed. Kept.
- **The three `translate()` wrappers are not how Illustrator would have written this file**, so a future round trip through Illustrator would flatten them and lose the shifts. That is a property of hand-editing an exported drawing at all, not of these three wrappers, and the alternative - rewriting roughly 60 coordinate pairs in place - is harder to review and no more durable. Left, and visible in the diff.
- **A guard script over image text.** A checker that failed the build when an SVG under `docs/images/` names a retired product was considered and not written. It needs a hand-maintained list of names, that list would have to not fire on the prose that legitimately explains the removals in `frontend-clients.md` and the migration notes, and the set it would guard is nine static diagrams that have now all been swept and that nobody is editing. It would cost more to keep than it would catch.

### Tripwires

One, and it was already in place: the `NOTE:` the implement stage left beside the font rule, recording that `MyriadPro-Regular` is named with no generic fallback, so every caption's width is whatever the reader's browser substitutes. Review's own finding about the caption size is the first consequence of exactly that hazard and is recorded at the same site. No new tripwire was needed elsewhere.

### Tickets filed

None. The one finding worth fixing was three attributes in one file and was fixed here; nothing else reached the filing bar.

### Tests

None added, and none cut - there were none to cut. The diff is one drawing and three Markdown pages; no `.cs`, `.d4`, `.d4l` or project file, and no test project reads `docs/images`. The project's testing rule asks for a characterization test when a ticket changes a subsystem's behaviour, and nothing here is a subsystem: the reproduction of "a picture contains the wrong words" is a render and a look, which is what review did. The gates that do cover this change - the link, size and migration-note checkers - all ran and pass.

## Carried forward

- **The 88 raster images under `docs/images/` have still not been surveyed** for screenshots of removed components. Review narrowed it slightly without answering it: all 93 referenced images resolve, the only three unreferenced ones are the service tray icons used through raw HTML, and no filename names a retired product. Whether any screenshot's *contents* show one is still unknown, and still not answerable by patching an SVG.
- **`.NET Framework` in the guides' prose** is wrong on this page and six others; filed separately as `bug-guides-describe-dot-net-framework` in `tickets/backlog/`.
- **`bug-reference-prose-names-unshipped-devices`** in `tickets/fix/` fixes the unsupported-device claim in prose on other pages. This ticket fixed the picture; the two share no file.
- **The link-check invocation in the fix ticket was stale** and the implement stage ran the current one instead. `tools/docs-convert/` and its pending-links list were deleted by `docs-remove-old-sources` and `.github/workflows/docs.yml` dropped the argument at the same time, so what ran here is what CI runs. No tracked file still tells anyone to pass it.
