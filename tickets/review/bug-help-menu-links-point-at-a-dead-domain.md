description: Five links in the development environment - three on its Help menu and two in its About box - opened web pages at the retired vendor's address, which serves nothing, so each one took the reader to a browser error. The one with a replacement now opens the project's own address and the other four are gone, and a new test stops the next sweep of that address from breaking every form document.
architecture: docs/modernization-plan.md#ws8-documentation
files: src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/Dataphoria.Designer.cs, src/windows/Dataphoria/Dataphoria.resx, src/windows/Dataphoria/AboutForm.cs, src/windows/Dataphoria/AboutForm.Designer.cs, src/client/Frontend.Client/ActionInterfaces.cs, src/client/Frontend.Client/ElementInterfaces.cs, tests/UI.Tests/RetiredDomainTest.cs, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv, docs/contributing/running-the-samples.md, docs/contributing/node-type-checklist.md
repro: verified
difficulty: medium
----
# Review: the Help menu and About box no longer link to a vendor that is gone

## What landed

The ticket's own decision, implemented as specified - **the removal, not the renamed-Help-item alternative**. The reasoning is the ticket's and I did not re-derive it: in an installed deployment *Dataphor Documentation* opens the local documentation, so a renamed Help item pointing at `https://github.com/dataphor/Dataphor` would exist only to open the page the About box now opens one item below it. If a reviewer prefers a Help-menu route to the project, the whole change is one `DropDownItems.AddRange` entry and one property block away; say so rather than re-deriving the tradeoff.

| Where | Before | After |
|---|---|---|
| Help > Alphora WebSite | `http://www.alphora.com/` | gone, with `Dataphoria.LaunchAlphoraWebsite()` |
| Help > Alphora Discussion Groups | `http://news.alphora.com/` | gone, with `Dataphoria.LaunchAlphoraGroups()` |
| Help > Web Documentation | `http://docs.alphora.com/` | gone, with `Dataphoria.LaunchWebDocumentation()` |
| About box, first link | `http://www.alphora.com`, text `www.alphora.com` | `Dataphoria.WebDocumentationUrl`, text `github.com/dataphor/Dataphor`, `AutoSize` |
| About box, third link | `news://news.alphora.com` | gone, with its caption and `linkLabel3_LinkClicked` |
| About box, second link | `http://www.icsharpcode.net` | untouched - a live project |

The Help menu is now *Dataphor Documentation*, one separator, *About*. Of the menu's two separators `toolStripMenuItem6` is the one that went, so the names left are 4 and 5, contiguous. `OpenWithShell` stays - `OpenDocumentation` still calls it twice - and *Dataphor Documentation* and F1 are untouched.

The About box's layout was closed up exactly as the ticket measured: `FLabel3` 278 to 246, `FLinkLabel2` 304 to 272, `FLvModules` 331 to 299, `ClientSize` 354 x 471 to 354 x 439. That keeps `FLabel3` at the y `FLabel2` had, the 4-dot gap above the module list, and the 9-dot bottom margin.

Two things beyond the chrome, both local fixes met along the way: the `/// <example>` doc comments on `ShowLinkAction.URL` and `HtmlBox.URL` now read `https://github.com/dataphor/Dataphor`, and the `OpenLink` remarks in `AboutForm.cs` no longer promise a news reader or three link labels.

## The guard, and what it is really for

`tests/UI.Tests/RetiredDomainTest.cs`, one case: every `*.cs` under `src` (`obj` and `bin` excluded) is scanned for the retired address, and the found set is asserted **equivalent both ways** to a recorded list of three - the BOP and DILX XML namespace names in `src/engine/Base/BOP/Dilx.cs`, `Inheritance.cs` and `Persistence.cs`. Those three are identities every `.dfd`, `.dfdx` and `.d4l` in every deployment carries, and the fixture records *why* beside them: the sweep this ticket performed is exactly the sweep that would break every form document in existence, and the next person to make it meets the warning instead of the strings.

Three things to check rather than take on trust:

- **The pattern is `[^\s"']*alphora\.com\b[^\s"']*`, case-insensitive.** The word boundary after `com` is what rejects `Alphora.Common`, the namespace of the WCF helpers under `src/protocol/Common`, which otherwise matches in nine files holding no address at all. Requiring a scheme instead would miss a displayed address with none (the About box's first link was one) and two of the three recorded namespace names.
- **The reported form is `path: what was found`**, the whole address rather than the bare domain, so the record reads as evidence. It carries no line number deliberately - an edit above a site would renumber it and churn the recorded list.
- **The guard was seen failing.** I put the `ActionInterfaces.cs` doc comment back and ran the fixture: it failed with `Extra (1): < "src/client/Frontend.Client/ActionInterfaces.cs: http://www.alphora.com" >`, naming the site. Then restored and re-ran green. Worth knowing for a re-check: the fixture reads source text, so a deliberate break needs no rebuild - `dotnet test --no-build --filter FullyQualifiedName~RetiredDomainTest` picks the edit up straight away.

This is the ticket's reproduction. The behaviour it prevents - a browser opening an error page - cannot be reproduced without the network, so the test is at the source instead, in the shape `HardCodedResourceNameTest` already uses here. No other test was added: the menu and About-box edits are declarations and geometry, which `DataphoriaFormConstructionTest` and `DataphoriaResourceTest` already cover.

## Where the trap was, and why the test set is what it is

`FLinkLabel1` had to become `AutoSize = true`, and this is the half that would otherwise have failed silently in a way a reviewer should confirm. `ControlConstruction.IsFixedCaption` treats any non-autosizing `Label` with text as a fixed caption, and `LinkLabel` derives from `Label`; `CaptionFits` then wraps the text to the control's width and fails it if the wrapped height exceeds the control's height. `DataphoriaFormConstructionTest._captionsNarrowerThanTheirText` is an empty list asserted both ways, so a clipped caption is a failing test. The new text is 28 characters against 15 in a label 100 design dots wide. `AutoSize` takes it out of that pass entirely and matches `FLinkLabel3`, the sibling that was removed. **The recorded `Size(100, 23)` was deliberately left alone** - it is a design-time number the font scale pass multiplies, and `AutoSize` makes the control compute its own; guessing a wider one is how the next font change re-clips it.

## Tests run (implement stage: targeted, filtered)

```
dotnet build Dataphor.slnx                                  # Build succeeded, 0 errors
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~RetiredDomainTest|FullyQualifiedName~DataphoriaFormConstructionTest|FullyQualifiedName~DataphoriaResourceTest|FullyQualifiedName~DataphoriaHelpTargetTest|FullyQualifiedName~HardCodedResourceNameTest|FullyQualifiedName~ScalingBaselineTest"
# Passed! - Failed: 0, Passed: 21, Skipped: 0, Total: 21, Duration: 2 s
```

Why those six: the new guard; the geometry and caption pass that would catch a control pushed outside the window or a clipped caption; the recorded resource counts for the two edited `.resx` files (`AboutForm` still 3 compiled entries, `Dataphoria` still 2 - the deleted entries are design-time `<metadata>`, not `<data>`); the fixture covering the help code in `Dataphoria.cs`; and the two source-scanning fixtures that read the `src/windows` tree this diff edits. No pre-existing failures surfaced and `tickets/.pre-existing-error.md` was not written.

**Documentation checks, measured on this tree:**

```
python tools/docs-migration-notes/check_notes.py      # 278 entries on 23 pages, 0 errors
python tools/docs-size-check/check_size.py            # 47 files checked, 0 over the limit, 0 excepted
python tools/docs-link-check/check_links.py docs      # 555 files scanned, 4185 links checked, 0 errors
```

`docs/migration-notes/extensions-user-interface.md` is **3,401 words** after the entry, against the 4,000-word cap - so `debt-split-the-user-interface-migration-notes-page` did buy the room, and 599 words are left. The entry's `pages.tsv` key is `14eac16856ef`.

## What to go after in review

- **The migration-notes entry is the compatibility surface here**, since three deleted members are `public` on `Alphora.Dataphor.Dataphoria.Dataphoria` and that is a compile break for a custom C# extension. Read it for whether it says plainly that *nothing a form document or an application contains is affected* - the BOP and DILX namespace names are called out in it for exactly that reason - and whether `Look for` (the three method names and `alphora.com`) is what an extension holder would actually grep.
- **The About box's geometry is arithmetic I did not see on screen.** The construction pass asserts every child fits its parent's client area and no caption clips, at 96 dots per inch in a resolution-unaware process, and it passes - but nobody has opened the window. Starting Dataphoria and opening *Help > About* is the cheap confirmation; `driving-dataphor-winforms-by-hand` is the route if a reviewer wants it measured at 192 dots per inch too, where the form's 6-by-13 font baseline is what carries the new coordinates.
- **The `NOTE:` at `FLinkLabel1`** records that the discussions link went because the project has GitHub discussions turned off (checked 2026-12-08 through the API, `has_discussions: false`) and that this is where it goes back if that changes. Check that is where a reviewer would look for it rather than, say, in the migration notes.
- **Tab indices are now 0, 1, 3, 4, 5, 6, 7, 8** - 9 and 10 went with the removed controls, and 2 was already missing before this ticket. Left alone deliberately: renumbering a designer file's tab order is a bigger diff than the gap is worth.

## Deliberately out of scope, with a recommendation on each

Seven more occurrences of the address remain in the tree, all outside `src`, so the new guard does not see them. Each is content rather than product chrome, and each raises a question this ticket did not research.

- `samples/Sample.Components/Documents/Sample05.dfd` (three: the `htmlbox` element's `url` and two literals in the form's own D4 expression) and `Sample05Docs.dfd` (two, in the sample's explanatory `statictext`). **Worth one ticket between them**, and it is a real user-visible fault: the sample's embedded browser shows "navigation to the webpage was canceled" to anyone running the samples, which `docs/contributing/node-type-checklist.md` already records. The question it has to answer first is what a sample's example URL should be - a local `file:` URL the sample writes beside itself demonstrates the control without depending on the network, which is how the checklist's own probe exercised it. `feat-` or `bug-`; I would file it `bug-` on the strength of the visible error.
- `docs/developers-guide/devices.md:33`, `docs/users-guide/tutorial-movie-rental.md:72`, `tools/editor-support/bbedit/README.md:50` - three prose links. **One `debt-` ticket, low priority.** Note that `tools/docs-link-check/check_links.py` counts an external link and never fetches it, so these are invisible to the repository's own link check and will stay so; whoever files it should say what replaces a sentence that tells the reader to download a kit from a vendor that is gone, which is the part that needs a decision rather than an edit.
- `AboutForm.Designer.cs`'s `FLabel1` still reads "Dataphoria (c) 2001-2006 Alphora. All Rights Reserved." **No ticket from me**: that is a copyright line rather than a link and changing it is a legal question, not an engineering one.
- `docs/contributing/node-type-checklist.md:90` called the domain "dead". Taken: it now says the name resolves and the handshake fails, which is what was measured. `docs/contributing/running-the-samples.md`'s by-hand record said the About box has "three links", which this change makes stale, so it now carries a dated sentence saying what changed - the same shape that paragraph already uses for the *Dataphor Documentation* observation it predates.
- `tickets/plan/debt-guard-internal-paths-in-tracked-files` proposes a different source guard - path *shapes* in build files, not addresses. Still separate subjects; the new fixture was not folded into it.

## No tripwires

Nothing conditional was parked in the code by this ticket. The one `NOTE:` added (at `FLinkLabel1`) records a product decision and where to undo it, not a concern that becomes work if something trips.
