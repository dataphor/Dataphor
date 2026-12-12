description: The security library shipped four forms for managing user groups, a feature the engine no longer has, so none of them could be opened; they are deleted, the dead "Groups" button that opened one of them is gone from the shipping sample, and three attributes that never did anything have been taken off one surviving form.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/Security/Documents/RoleRightBrowse.dfd, samples/Sample.Shipping/Documents/Setup.dfd, tests/UI.Tests/FormDocumentNodeTreeTest.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/DAE.Server.Tests/FormCustomizationTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md, tools/docs-migration-notes/pages.tsv, tools/docs-migration-notes/README.md, AGENTS.md
----
Content change to a shipped library's documents and a sample's, with the four test lists that recorded them drained and one migration-note entry added. No C# behaviour changed and no test was added: the change makes three existing corpus passes strictly stronger instead.

## What landed

**Four documents deleted** from `libraries/Security/Documents/`: `GroupManage.dfd`, `GroupRightBrowse.dfd`, `GroupRoleBrowse.dfdx` and `GroupDeviceUserBrowse.dfdx`. They are one feature's user interface - `GroupManage` is the root, with a detail notebook whose pages open `UserBrowse`, `GroupDeviceUserBrowse` and `GroupRoleBrowse`, and a **Rights...** action opening `GroupRightBrowse`. Nothing creates the `Security.Group`, `Security.GroupRole` or `Security.GroupDeviceUser` views they name, so each failed to open on 3.1 as on .NET 10.

**The shipping sample's dead button**, in `samples/Sample.Shipping/Documents/Setup.dfd`: the `showformaction` that opened `Form('Security', 'GroupManage')`, the `statictext` that described it and the `trigger` that ran it, all three together because the trigger names the action.

**Three attributes off one surviving form.** `libraries/Security/Documents/RoleRightBrowse.dfd`'s `<search bop:name="MainSearch">` no longer carries `title`, `document` or `lookupcolumnname`. `ISearch` publishes one property, `TitleAlignment`, and `Search` adds none, so the client had always dropped these three with a `Member (…) not found` line and opened the form with an uncaptioned search box. Three lines leave the error list; nothing a user sees changes.

**The four lists that recorded the documents, all drained**: `FormCustomizationTest.Exclusions` (both entries), `FormDocumentNodeTreeTest._exclusions` (both entries, with the two strings and the reason constant no other reader had), `FormDocumentRoundTripTest._differences` (the `GroupRightBrowse.dfd` entry; the `RoleRightBrowse.dfd` one kept, its cause being an unrelated node default), and the designer-save migration-note entry that named both documents, put in the past tense. `ExpectedFormCount` 54 → 52 and `ExpectedCustomizationCount` 26 → 24, re-measured.

**One migration-note entry added**, `done`, on `docs/migration-notes/forms-and-the-windows-client.md`, covering the deletion and the attribute removal as one change, with its `pages.tsv` line.

## What this is now the test of

Draining the exclusion lists and correcting the two counts *is* the test change, and it makes three existing passes strictly stronger: every one of the Security library's five remaining customizations must now load, difference and merge through a real in-process server with no entry excusing any of them; all 52 form documents must now deserialize with no deserializer errors at all; and `TheCorpusIsTheSizeItWas` holds the corpus at 52 forms and 24 customizations, so a document that stops being discovered fails rather than shrinking the pass. Both exclusion dictionaries are strict in both directions - an entry whose document now loads cleanly fails its case - so neither can outlive its defect.

## Review findings

**What was checked.** The implement-stage diff (`ticket(implement): debt-security-stale-form-documents`) was read before the handoff summary.

- **Both edited documents, byte for byte.** Each is ASCII, CRLF, no byte-order mark, with the `encoding="utf-16"` declaration that must stay wrong because the readers treat these files as text; all three properties hold after the edits, and the diffs are the one changed line and three removed lines claimed.
- **That `Setup.dfd` is still coherent.** The removed `showformaction`, `trigger` and `statictext` go together and no surviving element in the file - or in any other document in the tree - names `ShowFormAction`, `Trigger` or `StaticText1` of *this* document. The deliberate gaps in the `bop:name` numbering are left alone: a `bop:name` is an identity, not a sequence.
- **That nothing else in the tree reaches the four deleted documents.** A repository-wide grep for all four names finds only the migration notes, the tickets, the logs and the installer's build output. `Security.d4l` lists no documents, and the library's `Documents/EntryPoints.txt` names `UserBrowse`, `RoleBrowse` and a derived right browse - none of the deleted four. The rebuilt runtime layout under `artifacts/layout/debug/Libraries/Security/Documents/` holds the ten surviving files and none of the deleted ones.
- **That the three removed `search` attributes really were inert.** There is one node-type table in the product (`libraries/Frontend/Documents/Windows.NodeTypes.dnt`; the only other copy is a sample's), `search` resolves there to `Alphora.Dataphor.Frontend.Client.Windows.Search`, and the `Member (title) not found for class (…Search)` lines the drained test list recorded are the product's own evidence that the load never read them.
- **The two re-counted totals, measured two ways.** A tree-wide `find` and a walk of exactly the folders the corpus enumerator walks both give 52 `.dfd` and 24 `.dfdx`.
- **Whether deleting four documents orphans any node type.** All twenty element names the four documents used - including the less common `checkboxcolumn`, `datascriptaction`, `notebookframepage`, `sourceaction` and `tree` - still appear in the surviving corpus, so `docs/contributing/node-type-checklist.md`'s "21 node types named by no `.dfd` or `.dfdx` document" is unchanged, and its "every form document in the tree (76 of them)" is now exact.
- **The derived-form goldens.** No golden under `tests/goldens/frontend/` names `Security.Group`, `GroupRole` or `GroupDeviceUser`, so derivation is untouched.
- **The one scenario that would have made the deleted forms live rather than dead: a site upgrading a 2.0.x copy of the library, whose `Upgrades` scripts do create the whole Group feature.** They cannot resurrect it: `Upgrade.2.0.5.d4`'s first statement is `drop reference AddUser_Group`, and the script then references a `Group` table variable that nothing creates, so the upgrade fails before any Group object exists. `debt-security-upgrade-scripts-still-create-removed-group-tables` in `backlog/` already records this and owns the scripts.

**Fixed in this pass** - three wrong figures or statements in tracked prose, each measured before it was changed:

- `AGENTS.md` said the form-document corpus is "78 measured 2026-12-12". It is **76** (52 + 24, measured twice as above). The implement stage flagged this edit as taken beyond its ticket; the edit was right to make and the number was wrong.
- The new migration-note entry said the engine has "no `GroupName` operator". `System.GroupName` is a *type* and it exists - `create type GroupName like String`, `src/engine/DAE/Schema/SystemCatalog.d4:570` - and so does `System.CreateGroup`, whose implementation is a deprecated stub that returns without doing anything (`SystemCreateGroupNode`, `src/engine/Server/Runtime.Instructions/SecurityNodes.cs:55`). A reader who greps their catalog would have found both and doubted the entry. The entry now says what is actually absent - the `Groups` and `GroupParentGroups` tables, and the library's three views, which is what each document names - and that the surviving traces are inert. Its `pages.tsv` line was re-keyed, `5da847d89635` → `77ac05a5d9a5`.
- `tools/docs-migration-notes/README.md` said "The record is 318 entries over 30 pages", dated today. `check_notes.py` prints **321**; corrected.

**Major findings: none.** Nothing reached the filing bar, and nothing was found that a ticket would fit: the change is content removal with every reference, list and count accounted for, and the one adjacent defect it uncovers (the upgrade scripts) already has its ticket.

**Tripwires: none recorded.** Nothing found was of the "fine now, work later if X" shape. The nearest candidate, the upgrade scripts, is a real latent defect with a filed ticket rather than a conditional concern, so it stays a ticket.

**Judgement calls left as the implementer made them**, each weighed rather than waved through:

- **Five terms in the `Look for` cell** where `tools/docs-migration-notes/README.md` says three or four is *normal*. It is a norm, not a gate, and each of the five is a string an affected application would really contain; dropping one would cost a reader a search.
- **No new test.** The project's characterization rule does not bite: no subsystem's behaviour is ported or changed, and the one user-visible behaviour being removed is a button that failed. A test here would assert that a deleted file is deleted.
- **`ASaveGivesBackWhatTheLoadCouldNotRead` becoming the only cover for the designer writing back unread content**, now that no document in the corpus loads lossily. Agreed, and not a gap: that probe carries an unknown element, an unknown element nested inside one that loads, an unknown attribute and a dangling object reference, where the two real documents between them only ever lost one kind of attribute on one element.
- **Not run against a real client.** The claim that `RoleRightBrowse` looks exactly as it did rests on `Search` publishing no member for any of the three attributes - which is also why the load reported them as not found - rather than on a screenshot. That is sound enough for an attribute the client demonstrably never read.

## Tests and checks run

Build first: `dotnet build Dataphor.slnx` - 0 errors, 203 warnings, all pre-existing. Then one ring wider than the implement stage's set, run once, after the fixes above (which are prose only, so no code was re-covered):

| Command | Result |
|---|---|
| `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentNodeTreeTest\|FullyQualifiedName~FormDocumentRoundTripTest\|FullyQualifiedName~FormCustomizationSaveTest\|FullyQualifiedName~FrontendClientSerializationTest"` | 110 passed, 0 failed |
| `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormDocumentCorpusTest\|FullyQualifiedName~FormCustomizationTest\|FullyQualifiedName~FrontendDerivationGoldenTest\|FullyQualifiedName~SamplesCorpusTest"` | 117 passed, 0 failed; `Sample.Forum`, `Sample.Pubs` and `Sample.Shipping` inconclusive, each needing a SQL Server |
| `python tools/docs-migration-notes/check_notes.py` | 321 entries on 30 pages, 0 errors |
| `python tools/docs-size-check/check_size.py` | 56 files, 0 over the limit |
| `python tools/docs-link-check/check_links.py` | 564 files, 4,249 links, 0 errors |

The widened ring is the two form-document fixtures the diff edits plus the two sibling serialization fixtures in `UI.Tests`, and in `DAE.Server.Tests` the corpus and customization passes plus the derived-form goldens and the samples corpus, those being where a regression from a changed library document or sample document would surface. No part commands: the diff touches no build, test-infrastructure, lexer, parser or compiler code. No pre-existing failure was met.

## Known gaps carried forward

- **`Security.d4` and the library's upgrade scripts are untouched, deliberately.** The commented-out `AddUser_Group` reference at `Security.d4:87` stays, and `Upgrade.2.0.5.d4`, `2.0.7.d4`, `2.0.10.d4` and `2.0.11.d4` still build the whole Group feature for a 2.0.x upgrade that cannot complete. Owned by `debt-security-upgrade-scripts-still-create-removed-group-tables` in `backlog/`.
- **The inert engine remnants** - the `System.GroupName` type and the deprecated `System.CreateGroup`, `AddGroupToRole` and `SafeGrantRightToGroup` operators - are left exactly as they are. They are a compatibility surface an application may still name, and removing one would be its own decision.
