description: A shipped sample pointed its embedded web browser and its example link at the web address of the company that used to sell the product, which answers nothing, so the sample drew a browser error; both now point at something that works, and a test stops the dead address coming back in any form document.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: samples/Sample.Components/Documents/Sample05.dfd, samples/Sample.Components/Documents/Sample05Docs.dfd, docs/contributing/node-type-checklist.md, tests/UI.Tests/RetiredDomainTest.cs, src/client/Frontend.Client/ShowLinkAction.cs, docs/migration-notes/forms-and-the-windows-client.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# A sample no longer opens a web page that is gone — landed

`Sample05` of the components sample library demonstrates two nodes that take a web address: `showlinkaction`, which hands the address to whatever browser the machine uses, and `htmlbox`, which embeds one in the form. Both were seeded, in the initial open-source commit, with the web address of the company that used to sell this product. Nothing answers there — the name resolves and the host redirects to a secure address whose handshake offers no certificate at all — so the sample's whole point was a browser error page.

The two are now seeded differently, and deliberately so. The link action gets `https://github.com/dataphor/Dataphor`, this repository's own page, because that node opens the machine's modern browser and a live web address is the right demonstration there. The embedded box gets `file:///c:/`, a local path, because that node hosts the framework's `WebBrowser` control — the retired Internet Explorer control — and nothing in the product sets `FEATURE_BROWSER_EMULATION`, so the control runs in its default, very old document mode and no present-day website renders in it. The sample's two explanatory panes now name the addresses the form actually seeds and say why the box's default is a local path, and the node-type checklist's two rows record what each node draws today.

A second `[Test]` in `tests/UI.Tests/RetiredDomainTest.cs` is the reproduction and the guard: in every `.dfd` and `.dfdx` under `libraries`, `samples` and `tests/libraries`, every occurrence of the retired address must be one of the three XML namespace names the document format is identified by — `www.alphora.com/schemas/bop`, `www.alphora.com/schemas/ibop`, `http://www.alphora.com/schemas/dilx` — and must be the whole value of an `xmlns` attribute. It is a shape rule rather than a recorded list because the scale demands it: 125 occurrences across all 76 documents, every one a namespace declaration, so a list would be a diff on every new form document while the shape costs nothing to add one. A `url="http://www.alphora.com"` anywhere in any document fails it.

The implement stage is commit `ticket(implement): bug-a-sample-opens-a-web-page-that-is-gone`; the compatibility story for anyone whose own documents point at the same address is the new entry on [the forms migration-notes page](../../docs/migration-notes/forms-and-the-windows-client.md).

## Review findings

The implement diff was read before the handoff was read, and the sample document was compared against its state in the initial open-source commit rather than only against the diff.

### Claims re-measured rather than taken

Every measured figure in the handoff was reproduced independently, and all of them hold.

- **The replacement address answers.** `https://github.com/dataphor/Dataphor` returns 200 with no redirect, and it is this repository's own `origin`, so the fix does not swap one dead page for another. This is the claim most worth checking in a ticket about a dead link and the handoff did not state it as measured.
- **The text boxes really do fit the longer address.** The one claim in the handoff resting on arithmetic rather than on a screenshot, so it was re-derived from scratch with the product's own method (`MeasureString` of `Element.AverageChars` at two lengths, advance off the slope): in Segoe UI 9pt a declared width of 35 is 243 dots of text area, the 36-character address draws in 216 with GDI and 217 with GDI+, and `file:///c:/` in 55; in `Control.DefaultFont` it is 234 against 191. Both boxes stay at 35, and the answer does not turn on which font the theme supplies or on which text engine measures. The native edit control's two-dot formatting inset, recorded at `BaseElement.GetControlChromeWidth`, does not change it either.
- **The guard bites.** Confirmed, not merely re-run: `url="file:///c:/"` in `Sample05.dfd` was put back to `url="http://www.alphora.com"`, the fixture failed naming `samples/Sample.Components/Documents/Sample05.dfd(22)`, and the file was restored byte-for-byte (`git diff` over `samples` empty) and re-run green.
- **125 occurrences across 76 files, all of them namespace declarations** — reproduced by transcribing both of the fixture's regular expressions outside the test. 76 is also the whole corpus, so "every document carries one" is exact; and the corpus cannot silently shrink without `FormDocumentNodeTreeTest` failing, which counts it at 52 forms and 24 customizations.
- **Nothing in the product sets `FEATURE_BROWSER_EMULATION`** — the only two occurrences of that name in the tree are the two prose sentences this ticket added.
- **The forms migration-notes page measured 3,231 words before the entry and 3,599 after**, by the size checker's own counting, against its 4,000 limit.
- **The static `url="file:///c:/"` on the `showlinkaction` element really is original**, present in the initial open-source commit, so it is not a probe's mutation left in a shipped sample.
- Two handoff figures are off and neither changes anything: the build reports 203 warnings, not "0 warnings" (all pre-existing and repo-wide; errors are what is zero), and the fix ticket's wider sweep including the `.d4l` descriptors is 160 occurrences across **111** files, not 113.

### Defects found

None. The change is three address values, two sentences of sample prose, two checklist rows, a migration-note entry and a test; the addresses were checked for reachability and for fit, the prose against what the nodes now do, and the test against both a passing and a failing tree.

### Fixed in this pass

- **The document scan resolved its paths by hand** — `Path.Combine(TestRepository.Directory, relativePath)` where every other fixture that walks the same corpus calls `TestRepository.Resolve`, which exists for exactly this and is the one place that knows a corpus path arrives with forward slashes. Now `Resolve`.
- **The fixture's class comment said "This pass" of what are now two passes.** It names the C# pass explicitly, so a reader does not carry "the exceptions recorded and asserted both ways" — true of the C# pass, which asserts an exact list — over to the document pass, which asserts a shape and is empty-or-fail.

### Parked as a tripwire

- **`ShowLinkAction.URL` validates by constructing a `Uri`**, so a value that is not an absolute address raises `UriFormatException` from the property setter rather than a Dataphor error with a code. It is reachable from this very sample — clear the address box, press Execute — but harmless in the tree as it stands, since no shipped document writes an empty or relative `url` and the serializer never writes the property at its default. Entirely pre-existing, outside this ticket's root cause, and generalising it into "nodes should validate their own property values" would be a class claim on one instance with no survey behind it. So it is a `NOTE:` at the setter in `src/client/Frontend.Client/ShowLinkAction.cs` naming both revisit conditions, not a ticket.

### Checked and deliberately left alone

- **The two remaining reader-facing links to the retired address in the guides** — `docs/developers-guide/devices.md` tells the reader to check the vendor's site for the latest devices and `docs/users-guide/tutorial-movie-rental.md` sends them there to download a development kit. Same class of defect as this ticket's, and both are already owned by the open `plan/debt-documentation-still-sends-readers-to-the-vendor`, which also covers the copyright footer in `tools/editor-support/bbedit/README.md` and explains why replacing a promise of a downloadable kit is a decision rather than an edit. Nothing filed.
- **No other shipped document has a `url` at all.** A sweep of `url=` and `href=` over every `.dfd` and `.dfdx` finds exactly the two in `Sample05`, so the class is swept rather than merely this instance fixed.
- **The `.d4l` library descriptors stay outside the scan**, as the implement stage reasoned: they carry the same namespace attribute and nothing an address could hide in. Measured — 21 of the 181 `.dfd`/`.dfdx`/`.d4l` occurrences are in the `legacy/` tree and the rest are namespace declarations.
- **No test was cut and none added beyond the implementer's.** The one test added is the reproduction at the lowest layer that shows the defect, and the address values themselves are data already read by `FormDocumentRoundTripTest` and `FormDocumentNodeTreeTest`.
- **The forms page's remaining 401 words of headroom** got no `NOTE:`, because `tools/docs-size-check/check_size.py` is already the tripwire — it fails the next entry that overruns, and the page has split before, so the pattern a reader needs is visible beside it.

### Commands run

Built first, then one test set, one ring wider than the implement stage's — its three fixtures plus `NodeTypeChecklistTest`, which reads the checklist page this diff edits, and `NodeTypeRegistrationTest` beside it.

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests/UI.Tests.csproj --no-build --filter "FullyQualifiedName~RetiredDomainTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~NodeTypeRegistrationTest"
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
```

Build: 0 errors. Tests: 113 passed, 0 failed, in one second — re-run after the comment-only edit to `ShowLinkAction.cs` and the build that followed it. `check_notes.py`: 337 entries on 32 pages, 0 errors. `check_size.py`: 60 files, 0 over the limit. `FormDocumentCorpusTest` and `FormCustomizationTest` in `DAE.Server.Tests` parse and merge the same documents against a real server and were not run: this diff changes three attribute values and no document structure, and the two UI fixtures that deserialize and re-serialize every form already cover that.

## Known gaps

- **Nothing was opened in the running client, in this stage or the implement stage.** Neither the link action opening a browser on the GitHub page nor the box drawing the drive listing was observed; both were measured in the fix stage against a plain Windows Forms `WebBrowser`, and the width question was answered by arithmetic that reproduces exactly. The nodes themselves are unchanged — only the data they are seeded with — so the risk is confined to the width question and to a typo in an address, and the first was measured twice and the second is one HTTP request.
- **`file:///c:/` assumes the client machine has a browsable `C:` drive.** Every Windows machine has the drive, and this same document already shipped that exact address as the link action's static `url`. A reader whose `C:` is not browsable sees a folder-not-found page rather than a browser error, which still demonstrates what the node does.
