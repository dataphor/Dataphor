description: Five links in the development environment - three on its Help menu and two in its About box - open web pages at the retired vendor's address, which serves nothing, so each one takes the reader to a browser error. Point the one that has a replacement at the project's own address and take out the four that have none.
prereq: debt-split-the-user-interface-migration-notes-page
architecture: docs/modernization-plan.md#ws8-documentation
files: src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/Dataphoria.Designer.cs, src/windows/Dataphoria/Dataphoria.resx, src/windows/Dataphoria/AboutForm.cs, src/windows/Dataphoria/AboutForm.Designer.cs, src/client/Frontend.Client/ActionInterfaces.cs, src/client/Frontend.Client/ElementInterfaces.cs, tests/UI.Tests/HardCodedResourceNameTest.cs, tests/UI.Tests/DataphoriaFormConstructionTest.cs, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: medium
----
# The Help menu and About box link to a vendor that is gone

## What is wrong, and what was measured

The development environment carries five links to the web, written when the product was sold commercially:

| Where | What it opens | Public method behind it |
|---|---|---|
| Help > Alphora WebSite | `http://www.alphora.com/` | `Dataphoria.LaunchAlphoraWebsite()` |
| Help > Alphora Discussion Groups | `http://news.alphora.com/` | `Dataphoria.LaunchAlphoraGroups()` |
| Help > Web Documentation | `http://docs.alphora.com/` | `Dataphoria.LaunchWebDocumentation()` |
| About box, first link (`www.alphora.com`) | `http://www.alphora.com` | `AboutForm.linkLabel1_LinkClicked` (private) |
| About box, third link (`news://news.alphora.com`) | `news://news.alphora.com` | `AboutForm.linkLabel3_LinkClicked` (private) |

**Measured 2026-12-08, from this machine, with `curl` and `nslookup`** - this is what upgrades the ticket from `repro: static`, and it also corrects the premise it was filed under. The domain is not unregistered: it resolves, and the apex and `www` both answer. What they answer with is nothing usable.

- `http://www.alphora.com/` and `http://alphora.com/` return **HTTP 301** to their `https://` form. The `https://` form **fails the TLS handshake**: the host resolves to three addresses of a shared website-hosting proxy (`proxy-ssl.webflow.com`), which sends a fatal TLS alert (`internal error`, alert 80) and presents **no certificate at all**. A browser shows a connection or privacy error, not a page. Switching the link to `https://` does not help; there is no working endpoint to point at.
- `docs.alphora.com` and `news.alphora.com` both resolve to one address and **accept no connection**: port 80 timed out on both, and so did port 119, the newsgroup port, on `news.alphora.com`.

So all five reach a browser error. The one recorded observation the project already had of this - `docs/contributing/node-type-checklist.md`, where a sample's `htmlbox` pointed at `http://www.alphora.com` and the embedded browser showed "navigation to the webpage was canceled" - is confirmed, and its reading ("that is the domain, not the control") is right; the mechanism is the failed handshake after the redirect rather than an unregistered name.

None of this is a port defect. The links worked when they were written, and `ui-dataphoria-port` made all five start the browser correctly again on .NET. What they start the browser *on* is the problem.

It is also inconsistent inside one menu. `ui-dataphoria-help-points-at-the-docs` pointed **Help > Dataphor Documentation** at the documentation the product installs, with `https://github.com/dataphor/Dataphor` as the fallback when no installed copy is there - held in the public constant `Dataphoria.WebDocumentationUrl`. So the Help menu has an item that reaches the real project and, two items below it, an item literally named *Web Documentation* that reaches a browser error.

## What it should do

**The decision this ticket settles:** of the five, exactly one has a replacement, and it is the one in the About box.

- **The three Help items go, with the three public methods behind them.** All three opened a page that no longer exists, and the address any of them would now point at - `https://github.com/dataphor/Dataphor` - is already what *Dataphor Documentation* falls back to and already in the About box after this change. Three menu items opening the page a fourth item already reaches is noise. The Help menu becomes **Dataphor Documentation**, a separator, **About**.
- **The About box's first link is repointed** to `Dataphoria.WebDocumentationUrl`, its text reading `github.com/dataphor/Dataphor`. The caption above it already says "For more information:", which is exactly what the link now is, and the About box is where a program's web address conventionally lives.
- **The About box's `news://` link goes, with its caption.** There is no newsgroup, and there is nothing to put in its place: checked 2026-12-08 through the GitHub API, `dataphor/Dataphor` has **discussions turned off** (`has_discussions: false`), so there is no discussions page to name. Issues are open, but an *Issues* link is not a replacement for "For online discussions about Dataphor" and inventing one is a product decision this ticket has no mandate for. If the project ever enables discussions, the item comes back - leave a `NOTE:` at the site saying so, so whoever turns it on finds the place.
- **The second About-box link, `www.icsharpcode.net`, is not touched.** It credits the code editor's authors and is a live project.

**The alternative that was considered and rejected:** keep one Help item, renamed (say *Dataphor on the &Web*), pointing at `WebDocumentationUrl`, and delete only the other two. It satisfies the same goal and is one line different in effect. Rejected because in an installed deployment *Dataphor Documentation* opens the local documentation, so that item would exist only to open the same page the About box opens one item below it. A reviewer who prefers a Help-menu route to the project should say so rather than re-derive it - the removal is the smaller surface, not the only defensible answer.

## What the menu removal actually touches

Three files, because a WinForms menu item is declared, constructed, configured, added to its parent and dispatched in five separate places:

- `src/windows/Dataphoria/Dataphoria.cs` - delete `LaunchAlphoraWebsite()`, `LaunchWebDocumentation()` and `LaunchAlphoraGroups()` (around line 1663) and their three `case` labels in `FToolStrip_ItemClicked` (around line 1732). `OpenWithShell` stays: `OpenDocumentation` still has two calls to it.
- `src/windows/Dataphoria/Dataphoria.Designer.cs` - delete the local declarations, the `new ToolStripMenuItem()` constructions, the per-item property blocks and the `LHelpToolStripMenuItem.DropDownItems.AddRange` entries for `FAlphoraWebSiteToolStripMenuItem`, `FAlphoraDiscussionGroupsToolStripMenuItem` and `FWebDocumentationToolStripMenuItem`. **Delete one of the two separators as well** (`toolStripMenuItem5` or `toolStripMenuItem6`): with the three items gone they become adjacent, and two separators in a row with nothing between them is a visible defect of its own.
- `src/windows/Dataphoria/Dataphoria.resx` - delete the `GenerateMember` `<metadata>` entries for the three items and for whichever separator goes. These are design-time metadata, not `<data>`, so `DataphoriaResourceTest`'s recorded count of 2 compiled entries for `Dataphoria.resources` is unaffected - confirmed by reading the file: its only `<data>` entries are `FTreeImageList.ImageStream` and `$this.Icon`.

## What the About box's layout needs

Two controls go - `FLabel2` ("For online discussions about Dataphor:") and `FLinkLabel3` - and they sit in the middle of a stack of absolutely positioned controls, so the band they occupied has to be closed up or the window keeps a hole in it. The geometry, in design dots as the designer file records them before the form's font scale pass:

| Control | Location | Size |
|---|---|---|
| `FLabel1` ("...For more information:") | 8, 200 | 336 x 26 |
| `FLinkLabel1` (the link being repointed) | 8, 226 | 100 x 23 |
| `FLabel2` - **remove** | 8, 246 | 190 x 13 |
| `FLinkLabel3` - **remove** | 8, 260 | 131 x 13 |
| `FLabel3` (the editor credit) | 8, 278 | 304 x 32 |
| `FLinkLabel2` (`www.icsharpcode.net`) | 9, 304 | 136 x 23 |
| `FLvModules` (the module list) | 8, 331 | 336 x 131 |
| the form's `ClientSize` | - | 354 x 471 |

Shift `FLabel3`, `FLinkLabel2` and `FLvModules` **up by 32 dots** (to y 246, 272 and 299) and reduce `ClientSize` to **354 x 439**. 32 rather than the 28 the two controls span is what reproduces the existing spacing exactly: `FLabel3` then takes the y `FLabel2` had, the 4-dot gap above the module list is unchanged, and the window's bottom margin stays 9 dots (439 - 430, as 471 - 462 is today). The three controls below are anchored, so a later resize still behaves.

**`FLinkLabel1` must become `AutoSize = true`.** This is the part that will fail a test if it is missed. The new text, `github.com/dataphor/Dataphor`, is 28 characters against the 15 of `www.alphora.com`, and the label is 100 dots wide with `AutoSize` off. `ControlConstruction.IsFixedCaption` in `tests/UI.Tests` treats any non-autosizing `Label` with text as a fixed caption - and `LinkLabel` derives from `Label` - then `CaptionFits` wraps the text to the control's width and fails it if the wrapped height exceeds the control's height. `DataphoriaFormConstructionTest._captionsNarrowerThanTheirText` is an **empty list asserted both ways**, so a caption that starts clipping is a failing test, not a silent cosmetic regression. Setting `AutoSize = true` takes the label out of that pass entirely and matches `FLinkLabel3`, the sibling being removed, which already carries `AutoSize = true` with a recorded `Size` the designer leaves in place. Do not widen it by hand instead: the recorded `Size` is a design-time number the font scale pass multiplies, and guessing it is how the next font change re-clips it.

## The guard this ticket owes, and the trap inside it

The behaviour - a browser opening an error page - cannot be reproduced in a test without the network, so the reproduction this fix owes is a guard at the source, in the shape the repository already uses for one: `HardCodedResourceNameTest` in `tests/UI.Tests` reads `src/windows` through `TestRepository.Resolve` and holds a recorded list of exceptions, asserted so that one appearing *or disappearing* is a diff.

Add one fixture in `tests/UI.Tests` that reads every `*.cs` under `src` (not just `src/windows`) and reports every occurrence of the retired domain, asserted equivalent to a recorded list. **The recorded list is the point of the test, more than the links are.** Scanning `src` today finds twelve occurrences in nine files:

- The **seven** in `Dataphoria.cs`, `AboutForm.cs` and `AboutForm.Designer.cs` that this ticket removes.
- **Two** XML documentation comments, `/// <example> http://www.alphora.com </example>`, on `ShowLinkAction.URL` in `src/client/Frontend.Client/ActionInterfaces.cs:270` and on `HtmlBox.URL` in `src/client/Frontend.Client/ElementInterfaces.cs:794`. These are a local, obvious fix met along the way: change both to `https://github.com/dataphor/Dataphor`. They document a property rather than being a link the product opens, so they owe no migration-notes entry.
- **Three that must never change**, and that are the reason this guard is worth its run time: `DilxDocument.DilxNamespace` (`http://www.alphora.com/schemas/dilx`) in `src/engine/Base/BOP/Dilx.cs`, `IBOPNamespaceURI` (`www.alphora.com/schemas/ibop`) in `src/engine/Base/BOP/Inheritance.cs` and `BOPNamespaceURI` (`www.alphora.com/schemas/bop`) in `src/engine/Base/BOP/Persistence.cs`. These are XML namespace **identities**, not addresses anything fetches: every `.dfd`, `.dfdx` and `.d4l` document in every deployment carries them, and the project's compatibility rules forbid changing those formats. A well-meant sweep of the dead domain - exactly the sweep this ticket performs - would break every form document in existence. Record them with that reason, so the next sweep meets the warning instead of the strings.

**The trap:** a case-insensitive search for `alphora.com` matches `Alphora.Common`, the namespace of the WCF helpers in `src/protocol/Common/WCF` - "alphora.common" begins with "alphora.com". Nine files match that way and none of them is a link. Require a word boundary after `com` (`(?i)alphora\.com\b`), which was verified 2026-12-08 to reject `using Alphora.Common.WCF;` and to find all twelve real occurrences. A pattern that also requires a scheme (`https?://`, `news://`) is **not** enough on its own: it misses `FLinkLabel1.Text = "www.alphora.com"`, which is a displayed address with no scheme, and it misses two of the three namespace constants, which is the half of the recorded list that matters most.

Scope the scan to `src` and say so in the fixture: the samples and the prose documents listed below are deliberately outside it.

## Deliberately out of scope

Named here so the handoff does not have to re-find them, and so review can decide whether any of them is worth a ticket of its own. Each is content rather than product chrome, and each raises a question this ticket has not researched (what a sample's example URL should be; what replaces a sentence telling the reader to download a kit from a vendor that is gone).

- `samples/Sample.Components/Documents/Sample05.dfd` - three occurrences: the `htmlbox` element's `url`, and two literals in the form's own D4 source expression.
- `samples/Sample.Components/Documents/Sample05Docs.dfd` - two occurrences, in the explanatory `statictext` of the same sample.
- `docs/developers-guide/devices.md:33`, `docs/users-guide/tutorial-movie-rental.md:72` and `tools/editor-support/bbedit/README.md:50` - three prose links. Note that `tools/docs-link-check/check_links.py` counts an external link and never fetches it, so these are invisible to the repository's own link check and will stay so.
- `docs/contributing/node-type-checklist.md:90` calls the domain "dead". Substantively right - the host serves nothing - but loose now that it has been measured. An optional one-line precision edit, not a requirement.
- `AboutForm.Designer.cs`'s `FLabel1` still reads "Dataphoria (c) 2001-2006 Alphora. All Rights Reserved." That is a copyright line rather than a link, and changing it is a legal question, not this ticket's.
- `tickets/plan/debt-guard-internal-paths-in-tracked-files` proposes a different source guard - path *shapes* in build files, not addresses. The two are separate subjects and neither waits on the other; do not fold this fixture into that ticket's design.

## The migration-notes entry

Owed, and not optional: `LaunchAlphoraWebsite()`, `LaunchWebDocumentation()` and `LaunchAlphoraGroups()` are **public** methods on `Alphora.Dataphor.Dataphoria.Dataphoria`, and deleting a public member is a compile break for a custom C# extension. The entry goes on `docs/migration-notes/extensions-user-interface.md`, where this program's two earlier Help-menu entries are, with a line in `tools/docs-migration-notes/pages.tsv`.

It should say: the three Help items and the two About-box links are gone, with those three public methods; what each opened and that none of it answers (the measured facts above, in one sentence); that *Dataphor Documentation* is unaffected and is the item that opens the documentation; that the About box's first link now opens `Dataphoria.WebDocumentationUrl`; and - the part a reader of the record most needs - that the BOP and DILX XML namespace URIs are unchanged and stay that way, so a `.dfd`, `.dfdx` or `.d4l` is untouched. `Look for`: the three method names and `alphora.com`. `What to do`: nothing for an application or a form document; an extension that called one of the three methods opens the address itself, or `Dataphoria.WebDocumentationUrl`.

**This is why the page split is a prereq.** Measured 2026-12-08, that page is 3,977 words against the 4,000-word cap `tools/docs-size-check/check_size.py` enforces - 23 words of headroom, and this entry is about 200. `debt-split-the-user-interface-migration-notes-page` makes the room. Design as though it has landed; if it has not, re-measure before concluding anything.

## TODO

- **Help menu.** Delete the three public `Launch...` methods and their three `case` labels in `Dataphoria.cs`; delete the three menu items and one of the two separators from `Dataphoria.Designer.cs` (declaration, construction, property block and `DropDownItems.AddRange` entry for each); delete the matching `GenerateMember` `<metadata>` entries from `Dataphoria.resx`. Leave `OpenWithShell` and `Dataphor Documentation` alone.
- **About box.** Point `linkLabel1_LinkClicked` at `Dataphoria.WebDocumentationUrl` instead of the literal; set `FLinkLabel1.Text` to `github.com/dataphor/Dataphor` and `FLinkLabel1.AutoSize` to `true` in the designer file. Watch the name resolution: inside namespace `Alphora.Dataphor.Dataphoria`, the identifier `Dataphoria` resolves to the class, but if the build disagrees, fully qualify it rather than adding a literal back.
- Delete `FLabel2`, `FLinkLabel3` and `linkLabel3_LinkClicked` - field declarations, constructions, property blocks, `Controls.Add` lines and the handler - and leave a `NOTE:` at `FLinkLabel1` recording that the discussions link was removed because the project has discussions turned off, and that this is where it goes if that changes.
- Close the gap: shift `FLabel3`, `FLinkLabel2` and `FLvModules` up 32 dots and set `ClientSize` to 354 x 439. Check `AboutForm.resx` for any `<metadata>` naming the two removed controls; its three `<data>` entries (`FPictureBox1.Image`, `toolTip.TrayLocation`, `$this.Icon`) must stay three, which is what `DataphoriaResourceTest` records.
- Fix the two `/// <example>` doc comments in `src/client/Frontend.Client/ActionInterfaces.cs` and `ElementInterfaces.cs`.
- Add the source-scan fixture in `tests/UI.Tests`, over `*.cs` under `src`, with the three BOP namespace constants as its recorded exceptions and the reason recorded beside them. Assert the found set equivalent to the recorded set, both ways. Use `TestRepository.Resolve`, exclude `obj` and `bin` paths as the two sibling fixtures do, and use a pattern with a word boundary after `com`.
- Verify the fixture fails before the fix: run it with the source edits reverted (or with one literal put back) and confirm it names the site. A guard nobody has seen fail is a guard nobody has tested.
- Add the migration-notes entry and its `pages.tsv` line; run `python tools/docs-migration-notes/check_notes.py`, `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py docs`.
- **Tests to run** (implement stage: targeted, with a filter, never a whole project): `dotnet build Dataphor.slnx`, then `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~<the new fixture>|FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~DataphoriaResourceTest|FullyQualifiedName~DataphoriaHelpTargetTest"` - the new guard, the pass that would catch a clipped caption or a control outside the window, the recorded resource counts for the two edited `.resx` files, and the fixture that covers the help code in `Dataphoria.cs`. Name the filter you used in the handoff.
- In the handoff: say which of the two Help-menu shapes you implemented and why, quote the measured documentation checks, and list the out-of-scope occurrences above with a recommendation on whether they deserve a ticket.
