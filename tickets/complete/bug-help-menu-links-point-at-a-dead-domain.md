description: Five links in the development environment - three on its Help menu and two in its About box - opened web pages at the retired vendor's address, which serves nothing, so each one took the reader to a browser error. The one with a replacement now opens the project's own address and the other four are gone, with a guard that stops the next sweep of that address from breaking every form document.
architecture: docs/modernization-plan.md#ws8-documentation
files: src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/Dataphoria.Designer.cs, src/windows/Dataphoria/Dataphoria.resx, src/windows/Dataphoria/AboutForm.cs, src/windows/Dataphoria/AboutForm.Designer.cs, src/client/Frontend.Client/ActionInterfaces.cs, src/client/Frontend.Client/ElementInterfaces.cs, tests/UI.Tests/RetiredDomainTest.cs, tests/UI.Tests/NodeTypes.cs, tests/UI.Tests/HardCodedResourceNameTest.cs, tests/UI.Tests/ScalingBaselineTest.cs, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, docs/modernization-plan/known-defects.md, docs/contributing/running-the-samples.md, docs/contributing/node-type-checklist.md
----
# Complete: the Help menu and About box no longer link to a vendor that is gone

## What shipped

Landed by `ticket(implement): bug-help-menu-links-point-at-a-dead-domain`, reviewed and extended here.

| Where | Before | After |
|---|---|---|
| Help > Alphora WebSite | `http://www.alphora.com/` | gone, with `Dataphoria.LaunchAlphoraWebsite()` |
| Help > Alphora Discussion Groups | `http://news.alphora.com/` | gone, with `Dataphoria.LaunchAlphoraGroups()` |
| Help > Web Documentation | `http://docs.alphora.com/` | gone, with `Dataphoria.LaunchWebDocumentation()` |
| About box, first link | `http://www.alphora.com`, text `www.alphora.com` | `Dataphoria.WebDocumentationUrl`, text `github.com/dataphor/Dataphor`, `AutoSize` |
| About box, third link | `news://news.alphora.com` | gone, with its caption and `linkLabel3_LinkClicked` |
| About box, second link | `http://www.icsharpcode.net` | untouched - a live project |

The Help menu is now *Dataphor Documentation*, one separator, *About*; *Dataphor Documentation* and F1 are untouched. The About box's layout closed up by the 32 design dots the removed pair occupied. The `<example>` doc comments on `ShowLinkAction.URL` and `HtmlBox.URL` name the project's address instead of the vendor's.

The removal, rather than a renamed Help item pointing at the project, was the implement stage's decision and this review did not reopen it: in an installed deployment *Dataphor Documentation* already opens the local documentation, so a renamed item would only duplicate what the About box now offers one line below it. Reversing it is one `DropDownItems.AddRange` entry and one property block.

## Review findings

### Checked and sound

- **No dangling references.** A tree-wide search for every removed member and designer field - `LaunchAlphoraWebsite`, `LaunchWebDocumentation`, `LaunchAlphoraGroups`, `FAlphoraWebSiteToolStripMenuItem`, `FAlphoraDiscussionGroupsToolStripMenuItem`, `FWebDocumentationToolStripMenuItem`, `toolStripMenuItem6`, `FLabel2`, `FLinkLabel3`, `linkLabel3_LinkClicked` - finds nothing outside the ticket board and the record pages that describe the removal.
- **The About box was rendered and read, which the implement stage could not do.** Its handoff flagged the new geometry as arithmetic nobody had seen. Constructed offscreen and drawn with `Control.DrawToBitmap` at 96 and at 192 dots per inch: at 96 the client area is 413 by 507 and `FLinkLabel1` autosizes to 177 by 21 at y 261, clear of `FLabel3` at 284; at 192 it is 767 by 1081 with the link 354 by 38 at y 556 and `FLabel3` at 606. The link's full text is drawn at both, the removed pair leaves no gap, and nothing is pushed outside the window. The `AutoSize` change is sound: the autosized height is *smaller* than the fixed 23 design dots it replaces, so the room below the link grew rather than shrank.
- **Two faults visible in those renders are older than this change and already recorded**: the replacement character in the copyright line, and `FLabel3`'s second line overlapping the editor credit's link. `FLabel3`'s spacing to the link below it is 26 design dots before and after this ticket, so neither was introduced here. `docs/contributing/running-the-samples.md` carries both.
- **`Dataphoria.WebDocumentationUrl` and the link's caption agree** - the constant is `https://github.com/dataphor/Dataphor` and the text is that address without its scheme.
- **The users' guide needed nothing.** `docs/users-guide/dataphoria.md` describes the help menu by what it offers rather than by its items, and is still accurate.
- **The migration-notes entry is the right shape for the compatibility surface.** Three deleted members were `public` on `Alphora.Dataphor.Dataphoria.Dataphoria`, so this is a compile break for a custom C# extension and nothing at all for an application, a form document or a deployment - which the entry says plainly. Its `Look for` cell names the three method names and the address, which is what an extension holder would grep.
- **Tab-index gaps left alone** (0, 1, 3, 4, 5, 6, 7, 8; 2 was already missing). Renumbering a designer file's tab order is a larger diff than the gap is worth.

### Found and fixed in this pass

- **The guard did not cover all of the product's C#, and the gap held the sharpest occurrence of all.** `RetiredDomainTest` scanned `src` only. `libraries/Frontend/Source` is compiled product code - `Frontend.Server.csproj`, in the solution - and `Production/DocumentBuilder.cs` there *writes* `www.alphora.com/schemas/bop` into every document the derived-form builder generates. A sweep of that line would have been invisible until a derived form failed to load, and the fixture written to prevent exactly that sweep could not see it. The scan now covers the C# under `src` and `libraries`, and records the builder's two occurrences alongside the three BOP and DILX ones. Confirmed by breaking it: a probe address added to `libraries/System.Internet/Source/FTPNodes.cs` failed the fixture naming that file, and was removed.
- **A fourth protected namespace identity was neither recorded nor mentioned.** `http://www.alphora.com/schemas/nodetypes` is the element a `.dnt` node-type document is served inside - a format the project's compatibility rules protect alongside `.dfd`, `.dfdx` and `.d4l`. It is built as a string in the Frontend library's own D4 (`libraries/Frontend/Documents/Register.d4` and `Upgrades/Upgrade.2.0.11.d4`), so no scan of C# will ever see it. The fixture's remarks now name it and say where it lives, and the migration-notes entry names it and `.dnt` beside the other three.
- **The same two helpers had been copied into a third fixture.** `RetiredDomainTest` arrived carrying verbatim copies of the source-enumeration and path-relativising methods already in `HardCodedResourceNameTest` and `ScalingBaselineTest`. Both now live once, as `TestRepository.CheckedInSources(params string[] roots)` and `TestRepository.RelativePath(path)`, and all three fixtures call them; the two now-unused `using System.Linq;` lines went with them. The shared method qualifies `System.IO.Directory` deliberately, because `TestRepository.Directory` is a string property that hides it - noted in its remarks so the next reader does not "simplify" it back into a compile error.
- **`docs/modernization-plan/known-defects.md` K9 described four links that no longer exist.** Its closing sentence read "the five that open a web address are still unexercised". The row is a closed historical record, so it keeps its counts and gains a dated clause saying four of those five were deleted by this ticket and what the row now counts.
- **Two stale figures in `tools/docs-migration-notes/README.md`.** It quoted the record as 277 entries over 22 pages; the tool reports 278 on 23 (the page count went stale with the previous ticket's page split, the entry count with this one). A second figure further down said "today's names 277 on 23". Both corrected to what `check_notes.py` prints.
- **Editing a migration-notes entry re-keys it.** The entry's `pages.tsv` key is a hash of the whole entry text, not of its opening words, so amending the entry turned `check_notes.py` from green to two errors until the key was updated from `14eac16856ef` to `74654697f690`. Worth knowing before touching a landed entry.
- **Two stale counts inside `RetiredDomainTest`'s own prose** - "the three remaining occurrences" and "two of the three namespace names below" - corrected to match the five now recorded.

### Found and filed, deliberately out of this ticket

Both were raised by the implement stage as out of scope with a recommendation, and both survive the filing bar: each is a present-tense fault a reader meets, not a conditional one, and each needs a decision before it needs an edit. No open ticket claimed either site.

- `tickets/backlog/bug-a-sample-opens-a-web-page-that-is-gone` - `Sample05` points its embedded browser and its example link at the retired address, so the sample draws a browser error. Five occurrences across two documents, and the decision it needs first is what a sample's example URL should be.
- `tickets/backlog/debt-documentation-still-sends-readers-to-the-vendor` - three prose places that tell a reader to visit the vendor's site or download a development kit from it. Two promise something the project does not have, which is the part that needs a decision; the third is a contributed file's copyright footer, the same kind of question the About box's copyright line was left alone for.

### Tripwires parked

- **`NOTE:` in `RetiredDomainTest`, at the scan roots**: the scan reads C# only, because that is where an address something opens can hide. A URL written into a `.resx`, an `app.config` or a `.d4l` under those roots would not be seen; if one ever is, the fix is to widen that fixture's file pattern rather than to add a second fixture.
- The implement stage's own `NOTE:` at `FLinkLabel1` stands and was checked: it records that the discussions link went because the project has GitHub discussions turned off (2026-12-08) and that the link's own site is where it goes back if that changes. That is where a reader looking at the removed control will meet it.

### Declined, with the reason

- **`AboutForm.Designer.cs`'s `FLabel1` still reads "Dataphoria (c) 2001-2006 Alphora. All Rights Reserved."** Not filed. It is a copyright notice rather than a link, and what a copyright line should say is a legal question, not an engineering one.
- **`FLinkLabel1`'s recorded `Size(100, 23)` left in place** under `AutoSize = true`, where the layout engine ignores it. Removing it is tidier; leaving it keeps a design-time number that a designer round-trip would rewrite anyway, and guessing a wider one is how the next font change re-clips the caption. Not worth a diff either way.
- **`tickets/plan/debt-guard-internal-paths-in-tracked-files`** proposes a guard over path *shapes* in build files. Still a separate subject; the two fixtures were not merged.

## Tests and checks run

Build first, then one widened ring of `tests/UI.Tests` - the implement stage's six fixtures, plus every fixture that reads through `TestRepository`, since this review moved two methods into it.

```
dotnet build Dataphor.slnx
# Build succeeded, 204 warnings (all pre-existing), 0 errors

dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~RetiredDomainTest|FullyQualifiedName~HardCodedResourceNameTest|FullyQualifiedName~ScalingBaselineTest|FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~DataphoriaResourceTest|FullyQualifiedName~DataphoriaHelpTargetTest|FullyQualifiedName~DataphoriaSyntaxModeTest|FullyQualifiedName~DesignerRegistrationTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FrontendClientEditorAttributeTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~NodeTypeRegistrationTest"
# Passed! - Failed: 0, Passed: 154, Skipped: 0, Total: 154, Duration: 4 s
```

Documentation and record checks, all on this tree:

```
python tools/docs-migration-notes/check_notes.py            # 278 entries on 23 pages, 0 errors
python -m unittest discover -s tools/docs-migration-notes   # Ran 9 tests, OK
python tools/docs-size-check/check_size.py                  # 47 files checked, 0 over the limit, 0 excepted
python tools/docs-link-check/check_links.py docs            # 555 files scanned, 4185 links checked, 0 errors
```

No pre-existing failures surfaced, and `tickets/.pre-existing-error.md` was not written. No new test was added by this review: the one the implement stage wrote is the reproduction, and widening its scan is a change to that test rather than another one. The offscreen render of the About box was a throwaway console program in the session scratchpad, not a fixture - it asserts nothing, and `DataphoriaFormConstructionTest` already fails on a child outside its parent or a clipped caption.
