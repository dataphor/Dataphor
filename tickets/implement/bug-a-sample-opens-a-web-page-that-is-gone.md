description: One of the shipped samples points its embedded web browser, and the example link beside it, at the web address of the company that used to sell the product, which answers nothing, so the sample shows a browser error instead of a working page. Point each at something that works, and add a check so the dead address cannot come back in any form document.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: samples/Sample.Components/Documents/Sample05.dfd, samples/Sample.Components/Documents/Sample05Docs.dfd, docs/contributing/node-type-checklist.md, tests/UI.Tests/RetiredDomainTest.cs, tests/UI.Tests/NodeTypes.cs, docs/migration-notes/forms-and-the-windows-client.md
repro: verified
difficulty: easy
----
# A sample's web browser and example link open a page that does not exist

`Sample05` in the components sample library demonstrates two things side by side: an action that opens the machine's own browser at an address, and a control that embeds a web page inside the form. Both are seeded with the address of the company that used to sell Dataphor. That company is gone, so the embedded control draws a browser error page and the link opens one.

## What was measured

All of this was measured on 13 December 2026, by pointing a plain Windows Forms `WebBrowser` control - the same control the `htmlbox` element hosts - at each candidate address and reading back what it drew.

| Address | What happens |
|---|---|
| `http://www.alphora.com` - what the sample ships with | Redirects (301) to its secure form, whose handshake fails with no certificate at all. The control ends on Internet Explorer's own error page: document title `Navigation Canceled`, heading *Navigation to the webpage was canceled*, styled from `res://ieframe.dll/ErrorPageTemplate.css`. |
| `https://github.com/dataphor/Dataphor` - the project's page | Answers 200 and loads (252 KB of HTML, correct document title), but renders as unstyled stacked links - *Skip to content*, *Sign in*, *Products*, *Developers* - with no Dataphor content visible in the sample's 300 by 300 box. The control is the retired Internet Explorer control and nothing in this repository sets the `FEATURE_BROWSER_EMULATION` key, so it runs in its default, very old document mode and a present-day website does not render in it. |
| `file:///c:/` - a local path | Renders the drive's folder listing, with its Name and Date columns, offline and on any Windows machine. This is a documented use of the node: `IHtmlBox`'s own summary says the control shows "a web URL or a local or network folder", and the `showlinkaction` element in this same document already carries `file:///c:/` as its static `url` attribute. |
| `http://dataphor.org/` - the project's old domain | Redirects to the GitHub page above, so it is that row with an extra hop. `https://dataphor.org/` times out. Not a candidate. |

## The decision this ticket carries

The fix ticket asked what a sample's example address should be. The measurements above answer it, and the answer is different for the two controls, because the two controls reach different browsers:

- **The `ShowLinkAction` hands the address to the machine's own, modern browser**, so a live web address is exactly the right demonstration. It becomes `https://github.com/dataphor/Dataphor`, which is where the development environment's About box already points and what the `IShowLinkAction.URL` documentation comment already gives as its example.
- **The `HtmlBox` embeds the retired Internet Explorer control**, in which no present-day website renders. It becomes `file:///c:/`, which draws something real, works with no network, and is the use the node's own documentation describes.

The alternative of seeding both with one value was rejected: whichever value were chosen, one of the two controls would demonstrate a failure. Seeding them differently costs one extra sentence of explanation in the sample's own prose, which is a thing a sample is for. The alternative of shipping a small HTML page with the library and pointing the control at it was rejected too: a `file:` address is resolved on the *client* machine, and the sample library's files live on the server's, so the sample would be correct only when the two are the same machine - and nothing in the repository gives a form document a way to learn an installed library's directory.

## Stopping it coming back

`RetiredDomainTest` in `tests/UI.Tests` already guards the product's C# against this address: it records every occurrence under `src` and `libraries` and fails on one more or one fewer. Its own class comment says the samples' documents are "deliberately outside this scan" because "what should replace it is a question of its own" - the question this ticket answers. With the question answered, the documents can come inside the guard.

The browser error this ticket fixes cannot be reproduced without the network, so the reproduction is a source scan, which is the shape that fixture already has and the shape its remarks ask the next widening to take ("widen the pattern of `Sources` rather than adding a second fixture").

**It has to be a shape rule, not a recorded list.** Measured 13 December 2026, the form documents, customizations and library descriptors in the tree hold 160 occurrences of the address across 113 files, and every one of them is an XML namespace name: `www.alphora.com/schemas/bop`, `www.alphora.com/schemas/ibop` or `http://www.alphora.com/schemas/dilx`. Listing those file by file would be a list nobody could maintain and a diff on every new form document. So the assertion is: in a form document, every occurrence of the address is one of those three namespace names, appearing as the value of an `xmlns` attribute. A new `url="http://www.alphora.com"` anywhere in any document fails it; adding a document does not.

The enumeration already exists and should be reused rather than written again: `FormDocumentCorpus.Enumerate()` in `tests/UI.Tests/NodeTypes.cs` walks every `.dfd` and `.dfdx` under `libraries`, `samples` and `tests/libraries`, and is `internal` to the same assembly the fixture lives in. Keep `.d4l` descriptors out of this pass: they carry the same namespace attribute and nothing an address could hide in, and bringing them in would mean a second enumerator for no catch.

## Things to be careful of

- **Do not touch the `encoding="utf-16"` declaration** at the top of either document. Nearly every form document in the tree declares it while holding UTF-8 bytes; the product reads them through a `StreamReader` and so does `FormDocumentRoundTripTest`, whose comment records the quirk. A tool that "corrects" it breaks the file for everything that reads it.
- **Do not touch `xmlns:bop="www.alphora.com/schemas/bop"`** on either document, or the other two namespace names anywhere. They are the identity of the document format, not addresses; changing one would break every form document in existence. This is the warning the widened guard exists to deliver.
- Both documents are CRLF, ASCII, with no byte-order mark. Keep them that way.
- The address appears inside XML attribute values, with the prose attributes carrying escaped line breaks as `&#xD;&#xA;`. The replacements are all mid-sentence, so no line break handling is needed, but edit the attribute text rather than reformatting the attribute.

## The exact places

Five occurrences across the two sample documents, and two sentences in the by-hand checklist:

| File | Where | Now | Becomes |
|---|---|---|---|
| `Sample05.dfd` | line 3, the `source` expression, column `ShowLinkActionURL` | `&quot;http://www.alphora.com&quot;` | `&quot;https://github.com/dataphor/Dataphor&quot;` |
| `Sample05.dfd` | line 3, the same expression, column `HtmlBoxURL` | `&quot;http://www.alphora.com&quot;` | `&quot;file:///c:/&quot;` |
| `Sample05.dfd` | line 22, the `htmlbox` element | `url="http://www.alphora.com"` | `url="file:///c:/"` |
| `Sample05Docs.dfd` | line 13, the *ShowLinkAction* pane's `statictext` | "In this sample the ShowLinkAction defaults to http://www.alphora.com." | names the new address - proposed wording below |
| `Sample05Docs.dfd` | line 19, the *HtmlBox* pane's `statictext` | "In this sample the HtmlBox defaults to http://www.alphora.com." | names the new address and says why it is a local one - proposed wording below |
| `docs/contributing/node-type-checklist.md` | line 81, the `showlinkaction` row | "Not exercised with its shipped `http://www.alphora.com`, because that opens the machine's default browser into the operator's own session." | the same sentence with the new address |
| `docs/contributing/node-type-checklist.md` | line 90, the `htmlbox` row | "`Sample05`'s own `http://www.alphora.com` reaches nothing - measured 2026-12-08, ... that is the address, not the control." | replaced by what `Sample05` seeds now and what it draws |

Line numbers were read on 13 December 2026; search for the text rather than trusting them.

### Proposed prose for `Sample05Docs.dfd`

For the *ShowLinkAction* pane, replacing the one sentence:

> In this sample the ShowLinkAction defaults to https://github.com/dataphor/Dataphor, the project's own page, which opens in whichever browser the machine uses.

For the *HtmlBox* pane, replacing the one sentence:

> In this sample the HtmlBox defaults to file:///c:/, a local path rather than a web address: the control embeds the operating system's older web browser, in which a present-day website does not render, and it shows a local or network folder just as readily as a web page. Enter any address in the box to see another.

Adjust the wording if a better sentence suggests itself - the requirement is that the prose names the address the sample actually seeds and that the HtmlBox pane says why its default is local.

### One cosmetic thing to look at

The two text boxes that show these values are `width="35" maxwidth="35"`, a width in characters. `https://github.com/dataphor/Dataphor` is 36 characters, so the seeded value will not quite fit in the ShowLinkAction box. Open the form and look: if the value is visibly cut off, widen both boxes to `40` - both, so the pair stays matched. If it fits well enough, leave them. Either answer is fine; say which was chosen and why in the handoff.

## TODO

- Edit the three addresses in `samples/Sample.Components/Documents/Sample05.dfd` as the table above says, preserving CRLF, the absence of a byte-order mark, and the `encoding="utf-16"` declaration.
- Edit the two sentences in `samples/Sample.Components/Documents/Sample05Docs.dfd`, same care.
- Decide the text-box width question above by opening the form, and record the decision.
- Update the `showlinkaction` and `htmlbox` rows of `docs/contributing/node-type-checklist.md` so neither names the dead address, and so the `htmlbox` row records what the sample now seeds and what that draws.
- Widen `RetiredDomainTest` with a second `[Test]` in the same fixture, over `FormDocumentCorpus.Enumerate()`, asserting that every occurrence of the retired address in a form document or customization is one of the three XML namespace names. Keep the existing C# test and its recorded list as they are. Write the fixture's class comment and the new test's remarks so the next reader learns *why* the namespace names may never change, which is the warning the existing fixture exists to carry; correct the sentence in the class comment that says the samples' documents are deliberately outside the scan.
- Add a migration-notes entry on `docs/migration-notes/forms-and-the-windows-client.md`, which is the page for form documents. It was measured at 3,231 words of its 4,000 cap on 13 December 2026, so there is room for one entry and no split is needed - re-measure before writing. The entry's value to a reader is wider than the sample: it tells someone holding their own form documents that the vendor's address answers nothing, so any `showlinkaction` or `htmlbox` of theirs pointing at it draws a browser error. `Look for` should name the literal strings such a document would contain, and the namespace names should be called out as the thing that is *not* changing.
- Run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build: `dotnet build Dataphor.slnx`.
- Targeted tests: the new and existing cases of `RetiredDomainTest`, and `FormDocumentRoundTripTest` and `FormDocumentNodeTreeTest` for the two edited documents - the round-trip fixture reads every form document in the tree and has no recorded exception for `Sample05`, so an edit that disturbs it will show there. Use a `--filter` naming those fixtures; do not run the whole `tests/UI.Tests` project. Name the filters used in the handoff.
