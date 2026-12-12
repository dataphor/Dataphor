description: The security library shipped four forms for managing user groups, a feature the engine no longer has, so none of them could be opened; they are deleted, the dead "Groups" button that opened one of them is gone from the shipping sample, and three attributes that never did anything have been taken off one surviving form.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/Security/Documents/RoleRightBrowse.dfd, samples/Sample.Shipping/Documents/Setup.dfd, tests/UI.Tests/FormDocumentNodeTreeTest.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/DAE.Server.Tests/FormCustomizationTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md, tools/docs-migration-notes/pages.tsv, AGENTS.md
difficulty: easy
----
Content change to a shipped library's documents and a sample's, with the four test lists that recorded them drained and one migration-note entry added. No C# behaviour changed and no test was added: the change makes three existing corpus passes strictly stronger instead.

## What changed

**Four documents deleted** from `libraries/Security/Documents/`: `GroupManage.dfd`, `GroupRightBrowse.dfd`, `GroupRoleBrowse.dfdx` and `GroupDeviceUserBrowse.dfdx`. They are one feature's user interface - `GroupManage` is the root, with a detail notebook whose pages open `UserBrowse`, `GroupDeviceUserBrowse` and `GroupRoleBrowse`, and a **Rights...** action opening `GroupRightBrowse` (verified by grepping its `Form('Security', …)` calls). The engine has no group concept for them to reach, so each failed to open on 3.1 as on .NET 10.

**The shipping sample's dead button**, in `samples/Sample.Shipping/Documents/Setup.dfd`: the `showformaction bop:name="ShowFormAction"` that opened `Form('Security', 'GroupManage')`, the `statictext bop:name="StaticText1"` that described it, and the `trigger bop:name="Trigger"` that ran it. All three go together because the trigger names the action; leaving either behind turns a document that deserializes cleanly into one that does not. Every other `bop:name` in the file is untouched, the two spelling mistakes in the surviving text included.

**Three attributes off one surviving form.** `libraries/Security/Documents/RoleRightBrowse.dfd`'s `<search bop:name="MainSearch">` no longer carries `title`, `document` or `lookupcolumnname`; its `source`, `hint`, `bop:name` and both `searchcolumn` children are as they were. `ISearch` publishes one property, `TitleAlignment`, and `Search` adds none, so the client has always dropped these three with a `Member (…) not found` line and opened the form with an uncaptioned search box. Three lines leave the error list; nothing a user sees changes. That form is live - `RoleBrowse.dfdx`'s **Rights...** action opens it, and `RoleBrowse` is one of the library's three entry points.

**The four lists that recorded the documents, all drained:**

- `tests/DAE.Server.Tests/FormCustomizationTest.cs` - both `Exclusions` entries and the comment above them removed; the dictionary is empty, its `<summary>` intact, and its `NOTE:` reworded (it said "same shape as these", and there are no longer any "these").
- `tests/UI.Tests/FormDocumentNodeTreeTest.cs` - both `_exclusions` entries removed, `_searchMemberErrors` and `SearchMemberReason` deleted (no other reader), the `<remarks>` rewritten to say the list is empty and what an entry would be for, and the two asserted counts re-measured: `ExpectedFormCount` 54 → **52**, `ExpectedCustomizationCount` 26 → **24**.
- `tests/UI.Tests/FormDocumentRoundTripTest.cs` - the `GroupRightBrowse.dfd` entry removed from `_differences` with its comment; the `RoleRightBrowse.dfd` entry **kept**, its cause being unrelated (the grid gains `usenaturalmaxwidth="False"` from a node default BOP cannot match).
- `docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md` - the one entry naming both documents and the three attributes, put in the past tense with a sentence saying neither document names them now and where to read why.

**Five comments corrected**, all of which a later reader would otherwise have trusted. In `FormDocumentRoundTripTest.cs`: the comment on `serializer.UnreadContent = deserializer.UnreadContent;` in `SurvivesADesignerSave` (it said the two Security documents lose three attributes without that line), the `<remarks>` on `ASaveGivesBackWhatTheLoadCouldNotRead` (it called the two documents the only lossy loads in the corpus), and three quoted corpus counts of 54 in doc comments. In `AGENTS.md`, the **Form document corpus** paragraph's already-stale "(76 at the time of writing)" is now "(78 measured 2026-12-12)" - see *Scope taken beyond the ticket* below.

**One migration-note entry added**, `done`, on `docs/migration-notes/forms-and-the-windows-client.md`, covering the deletion and the attribute removal as one change, with its `pages.tsv` line (key `5da847d89635`). The re-keyed designer-save entry is `f46eeafde5a2` → `e1ed671b2793`.

## What this is now the test of, and why no test was added

Removing the four exclusion entries and correcting the two counts *is* the test change, and it makes three existing passes strictly stronger:

- every one of the Security library's five remaining customizations must now load, difference and merge through a real in-process server, with no entry excusing any of them;
- all 52 form documents in the tree must now deserialize into a node tree with **no** deserializer errors at all;
- `TheCorpusIsTheSizeItWas` holds the corpus at 52 forms and 24 customizations, so a document that stops being discovered fails rather than shrinking the pass.

A new test here would assert that a deleted file is deleted. The project's characterization rule does not apply: no subsystem's behaviour is ported or changed, and the one behaviour that *is* visible to a user - a sample's button failing - is being removed, not altered.

## What a reviewer should check

- **The two edited documents byte for byte.** Both hold ASCII with CRLF, no byte-order mark, and a wrong `encoding="utf-16"` declaration that must stay wrong (`FormDocumentCorpus` and the product both read these files as text through a `StreamReader` *because* the declaration lies, so a file re-encoded to match it stops being readable). Both were edited as exact byte replacements through Python rather than through an XML writer; `git diff` shows one changed line in `RoleRightBrowse.dfd` and three removed lines in `Setup.dfd`, and the CRLF/BOM state was asserted after each write. Worth confirming the diffs are that small and that nothing else moved.
- **That `Setup.dfd` is still a coherent document.** `ShowFormAction1`/`ShowFormAction2`, `Trigger1`/`Trigger2` and `StaticText`/`StaticText2`/`StaticText3` were deliberately **not** renumbered - a `bop:name` is an identity the document's own references use - so the file now has a gap in each numbering sequence. That is intentional churn avoidance, not an oversight.
- **Whether the re-counted 52 and 24 are right.** Re-measure rather than trusting the arithmetic: `find . -path ./artifacts -prune -o -name '*.dfd' -print | wc -l` gave 54 before the deletions and the `.dfdx` count 26, so 52 and 24. `TheCorpusIsTheSizeItWas` would have failed otherwise, and it passes.
- **The two rewritten doc comments in `FormDocumentRoundTripTest.cs`.** After this change no document in the corpus loads lossily, so the synthetic `ASaveGivesBackWhatTheLoadCouldNotRead` probe is the *only* thing proving a designer save gives unread content back. The implement ticket called that a deliberate consequence rather than a gap, on the ground that the probe covers strictly more than the two real documents did - an unknown element, a nested unknown element, an unknown attribute and a dangling object reference, against one attribute kind - and the rewritten `<remarks>` now says so. A reviewer who disagrees has a judgement call to make, not a defect to find.
- **The migration-note entry's `Look for` cell.** Five terms where three or four is the stated norm, with `Security.Group` annotated as also being the prefix of `Security.GroupRole` and `Security.GroupDeviceUser`. `RoleRightBrowse` is deliberately **not** in the cell: an application naming that document sees no change at all, so a reader who greps for it and misses draws the right conclusion. All five terms appear in the entry's own row (checked with the cross-check script in `tools/docs-migration-notes/README.md`).
- **That the minimal past-tense edit to the designer-save entry still records what the designer save used to delete.** The fix that entry records stands; only the present-tense clause about what the documents name was wrong.

## Scope taken beyond the ticket

One edit the ticket did not ask for: `AGENTS.md`'s form-document corpus count, "(76 at the time of writing)", which was already wrong by four before this change and would have been wrong by six after it. It now reads "(78 measured 2026-12-12)", measured. Flagged because `AGENTS.md` is outside the ticket's `files:` list; revert it if the reviewer would rather the number stayed hedged.

## Measurements

- `docs/migration-notes/forms-and-the-windows-client.md`: **3,187 words** of its 4,000-word cap after the new entry (2,952 before). No split needed; the child `saving-in-the-designer.md` is at 1,179.
- The record is 321 entries on 30 pages, 0 errors.
- Four files deleted, six edited, `pages.tsv` one line added and one key changed.

## Tests and checks run

The implement stage's targeted set, after `dotnet build Dataphor.slnx` (0 errors, 203 warnings, all pre-existing):

| Command | Result |
|---|---|
| `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentNodeTreeTest\|FullyQualifiedName~FormDocumentRoundTripTest"` | 108 passed, 0 failed |
| `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormCustomizationTest\|FullyQualifiedName~FormDocumentCorpusTest"` | 103 passed, 0 failed |
| `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormCustomizationTest" --logger "console;verbosity=normal"` | 25 passed - run to confirm the five Security customizations really load through a server rather than being skipped |
| `python tools/docs-migration-notes/check_notes.py` | 0 errors |
| `python tools/docs-size-check/check_size.py` | 56 files, 0 over the limit |
| `python tools/docs-link-check/check_links.py` | 564 files, 4,249 links, 0 errors (extra - the designer-save edit adds a cross-page link) |

No pre-existing failure was met. The build also mirrored the runtime layout, so `artifacts/layout/debug/Libraries/Security/Documents/` no longer carries the four documents - checked, because the layout project fails the build if a `.d4l` names a file it cannot provide.

## Known gaps

- **Nothing was run against a real client.** No pass opens `RoleRightBrowse` in the Windows client, so "the form looks exactly as it did" rests on reading `ISearch` and `Search` - which publish no property for any of the three attributes, so the client could never have used them - rather than on a screenshot. `WindowsClientSmokeTest` drives the client but only over a derived browse form of its own.
- **`Security.d4` and the library's upgrade scripts are untouched, deliberately.** The commented-out `AddUser_Group` reference at `Security.d4:87` stays, and `libraries/Security/Upgrades/Upgrade.2.0.5.d4`, `2.0.7.d4`, `2.0.10.d4` and `2.0.11.d4` still create the whole Group feature when a 2.0.x library is upgraded. That is the same removal at a different site with a different question behind it, owned by `debt-security-upgrade-scripts-still-create-removed-group-tables` in `backlog/`.
- **No regression ring was run** - that is review's to widen. The diff touches the form-document corpus passes and two libraries' documents, so the neighbouring fixtures are the rest of `tests/UI.Tests` and, in `DAE.Server.Tests`, `FrontendDerivationGoldenTest` and `SamplesCorpusTest` (`Sample.Shipping` is one of the three that need a SQL Server and is Inconclusive without one; derivation is unaffected either way, `Security.Group` not being a table variable, which was verified by grep against `tests/goldens/frontend/`).

## Review findings

(for the reviewer to fill)
