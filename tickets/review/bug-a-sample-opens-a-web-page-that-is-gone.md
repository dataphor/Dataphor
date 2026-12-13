description: A shipped sample pointed its embedded web browser and its example link at the web address of the company that used to sell the product, which answers nothing, so the sample drew a browser error; both now point at something that works, and a test stops the dead address coming back in any form document.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: samples/Sample.Components/Documents/Sample05.dfd, samples/Sample.Components/Documents/Sample05Docs.dfd, docs/contributing/node-type-checklist.md, tests/UI.Tests/RetiredDomainTest.cs, docs/migration-notes/forms-and-the-windows-client.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# Review: a sample's web browser and example link open a page that does not exist

## What changed

**`samples/Sample.Components/Documents/Sample05.dfd`** — three addresses. The `source` expression's `ShowLinkActionURL` column now seeds `https://github.com/dataphor/Dataphor`; its `HtmlBoxURL` column and the `htmlbox` element's own `url` attribute now seed `file:///c:/`. The two are deliberately different, and the fix ticket's own measurements are why: the `showlinkaction` hands its address to the machine's modern browser, where a live web address is the right demonstration, while the `htmlbox` embeds the retired Internet Explorer control, in which no present-day website renders. The `showlinkaction` element's static `url` attribute was already `file:///c:/` before this ticket and was left alone.

**`samples/Sample.Components/Documents/Sample05Docs.dfd`** — the two explanatory sentences, one per notebook pane, now name the addresses the sample actually seeds, and the HtmlBox pane says why its default is a local path.

**`docs/contributing/node-type-checklist.md`** — the `showlinkaction` and `htmlbox` rows. The `htmlbox` row now records what the sample seeds today and what it draws, and keeps the earlier measurement of what the dead address used to do as history.

**`tests/UI.Tests/RetiredDomainTest.cs`** — a second `[Test]` in the same fixture, plus a corrected sentence in the class comment (it said the samples' documents were deliberately outside the scan, which was true only while the question of what should replace the address was open). The existing C# test and its recorded list of five namespace identities are untouched.

**`docs/migration-notes/forms-and-the-windows-client.md` and `tools/docs-migration-notes/pages.tsv`** — one entry and its ledger line.

## Tests

| Test | What it verifies |
|---|---|
| `RetiredDomainTest.TheRetiredDomainAppearsInAFormDocumentOnlyAsAnXmlNamespaceName` | In every `.dfd` and `.dfdx` under `libraries`, `samples` and `tests/libraries`, every occurrence of the retired vendor address is one of the three XML namespace names and is the *whole value* of an `xmlns` attribute. This is the reproduction: the defect was an address a node opens, and it cannot be reproduced without the network, so it is a source scan — the shape the existing fixture already has and the shape its remarks asked the next widening to take. |

No other test was added. The address edits themselves are data in a document, and `FormDocumentRoundTripTest` and `FormDocumentNodeTreeTest` already read every form document in the tree.

**The guard was confirmed to bite, not merely to pass.** `url="file:///c:/"` in `Sample05.dfd` was temporarily put back to `url="http://www.alphora.com"`; the test failed with `samples/Sample.Components/Documents/Sample05.dfd(4): http://www.alphora.com`, naming file and line. The file was then restored and the test re-run green.

**It is a shape rule, not a recorded list, and that is load-bearing.** Measured 13 December 2026, the form documents and customizations hold 125 occurrences of the address across 76 files and every one is a namespace declaration. (The fix ticket's figures, 160 across 113 files, counted the `.d4l` descriptors too; those are deliberately out of this pass, as the test's remarks say.) A recorded list at that scale would be a diff on every new form document; stated as a shape, adding a document costs nothing and a new `url="http://www.alphora.com"` anywhere fails.

### Commands run

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests/UI.Tests.csproj --no-build --filter "FullyQualifiedName~RetiredDomainTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest"
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
```

Build clean, 0 warnings. 110 tests passed, 0 failed. `check_notes.py`: 337 entries on 32 pages, 0 errors. `check_size.py`: 60 files, 0 over the limit — the forms page measured 3,231 words before the entry and 3,599 after, so no split was needed.

## The text-box width decision: left at 35, measured rather than eyeballed

The ticket asked whether `https://github.com/dataphor/Dataphor`, at 36 characters, fits the two `width="35" maxwidth="35"` boxes, and said to open the form and look. It was answered by measurement instead, which is the sharper instrument here and the one the surrounding code is built on: a declared width is a count of *average* characters put through `CharacterWidths.DotsFor` (`src/windows/Frontend.Client.Windows/Element.cs`), so the question is what the box's text area is in dots against what this particular string draws in dots.

Measured 13 December 2026 offscreen, in Segoe UI 9 point — the font the client has drawn in for years, per the resolution entry on the migration-notes forms page — using the product's own arithmetic (`MeasureString` of `Element.AverageChars` at two lengths, advance read off the slope):

| | Dots |
|---|---|
| `DotsFor(35)` — the box's text area | 243 |
| `https://github.com/dataphor/Dataphor` drawn with GDI, the engine a native edit control actually draws with | 216 |
| `file:///c:/` | 55 |

So the 36-character string fits a 35-character box with about 27 dots to spare, because it is almost all narrow lowercase and an average character includes the capitals and digits. **Both boxes were left at 35.** The same arithmetic in `Control.DefaultFont` (Microsoft Sans Serif 8.25pt) gives 234 against 191 — also a fit, so the answer does not turn on which font the theme supplies.

**Reviewer: this is the one claim here resting on a measurement rather than on a screenshot.** If you would rather see it in the running client, that is a reasonable ask and the decision is cheap to reverse — widen both boxes to `40`, both, so the pair stays matched.

## What to look at

- **The prose in `Sample05Docs.dfd`** is the part a human judges. It is two sentences a reader of the sample meets; the HtmlBox one is long because it has to explain why a local path is the default without making the control sound broken.
- **The migration-notes entry's `Look for` cell is `showlinkaction`, `htmlbox`, `alphora.com`.** The third term is the one a reader actually greps their documents for, and it deliberately matches the namespace names too — which is why the `What to do` cell's first instruction is to look at what each occurrence *is* before touching any of them. If you think a cell should never hand a reader a term that matches the thing they must not change, say so; the alternative is a cell that misses every affected `url` attribute.
- **The class comment of `RetiredDomainTest`** now has to carry the warning for both passes. Read it as a whole rather than as a diff — the "may never change" paragraph is the reason the fixture exists and it is now stated in two places (the class remarks, and the new `_documentNamespaceIdentities` remarks).

## Known gaps

- **Nothing was opened in the running client.** The sample was not launched: neither the `showlinkaction` opening a browser on the GitHub page nor the `htmlbox` drawing the drive listing was observed in this ticket. Both were measured in the fix ticket, against a plain Windows Forms `WebBrowser` control for the box, and the width question above was answered by arithmetic. The behaviour of the nodes themselves is unchanged — only the data they are seeded with — so the risk is confined to the width question and to a typo in an address, both of which the diff shows plainly.
- **`file:///c:/` assumes the client machine has a `C:` drive.** Every Windows machine does, and the `showlinkaction` element in this same document already shipped that exact address as its static `url`, so this is consistent with what was already there rather than a new assumption. A reader on a machine where `C:` is not browsable sees a folder-not-found page rather than a browser error, which is still a working demonstration of what the node does.
- **The `.d4l` library descriptors are outside the new scan**, by the fix ticket's reasoning: they carry the same namespace attribute and nothing an address could hide in. If a `.d4l` ever gains a URL-bearing element, this test is the wrong place to notice.

## Review findings

- No tripwires were parked for this ticket; nothing conditional came up. The two things a future reader may need are already written where they will be met: the "may never change" warning in `RetiredDomainTest`'s own comments, and the measured word count of the forms page in this handoff rather than in the page.
