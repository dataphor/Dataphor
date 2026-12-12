description: The security library ships four forms for managing user groups, a feature the engine no longer has, so none of them can work; delete them, drop the dead "Groups" button from the shipping sample that opens one of them, and remove three attributes from one surviving form that the search box it is on has no use for.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/Security/Documents/GroupManage.dfd, libraries/Security/Documents/GroupRightBrowse.dfd, libraries/Security/Documents/GroupRoleBrowse.dfdx, libraries/Security/Documents/GroupDeviceUserBrowse.dfdx, libraries/Security/Documents/RoleRightBrowse.dfd, samples/Sample.Shipping/Documents/Setup.dfd, tests/UI.Tests/FormDocumentNodeTreeTest.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/DAE.Server.Tests/FormCustomizationTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md, tools/docs-migration-notes/pages.tsv
----
## The decision, settled

**Delete the Group forms. Remove the three attributes from `RoleRightBrowse.dfd`.** Both are option 1 of the plan ticket's two arms, and the research below settles why neither needs the owner: the feature those forms are for is not partly gone, it is wholly gone from the engine, and restoring it is a feature nobody has asked for; and the three attributes have never done anything in any version of the product, so removing them changes nothing a user sees.

The plan rule for a shipped library is that its contents are not changed "without a ticket that says so explicitly". This is that ticket, and it says so explicitly: the five documents named below are to be deleted or edited as described. Fully reversible - the files are in git history, and nothing but the migration-note entry records the deletion.

## What the research found, and how the scope grew

The plan ticket named two documents on its first arm. There are **four**, and they are one feature's user interface, not two strays. `libraries/Security/Documents/GroupManage.dfd` is the root of the cluster: a "Manage Groups" form with a tree of groups, a detail notebook whose three pages open `UserBrowse`, `GroupDeviceUserBrowse` and `GroupRoleBrowse`, and a **Rights...** action that opens `GroupRightBrowse`. So:

| Document | What it names that does not exist |
|---|---|
| `GroupManage.dfd` | `System.Groups`, `System.GroupParentGroups`, `System.GroupName()`, `Security.Group`, `AddGroup` |
| `GroupRightBrowse.dfd` | `Security.Group`, `Groups`, `GroupRightAssignments`, `GroupHasRight`, the type `System.GroupName`, `GroupRights_Update`, `EditGroupRights` |
| `GroupRoleBrowse.dfdx` | `Security.GroupRole` (its ancestor expression), `GroupRole` |
| `GroupDeviceUserBrowse.dfdx` | `Security.GroupDeviceUser` (its ancestor expression), `AddGroupDeviceUser`, `SetGroupDeviceUserPassword` |

None of those names is anywhere in `src/` or `libraries/` (grepped 2026-12-12 for `GroupParentGroups`, `System.Groups`, `GroupHasRight`, `GroupRightAssignments` and `GroupName()` across both trees; the only hits are the Frontend derivation engine's own unrelated use of the word "group" for a form's column groups). `libraries/Security/Documents/Security.d4` creates no `Group`, `GroupRole` or `GroupDeviceUser` and carries the feature's one visible trace at line 87, a commented-out `reference AddUser_Group { Group_Name } references Group { Name }`. **Deleting two of the four would be worse than either extreme**: it would leave `GroupManage.dfd` opening two documents that are not there, so all four go together.

**A shipped sample has a dead button for it.** `samples/Sample.Shipping/Documents/Setup.dfd` - the shipping sample's setup form - has a **Groups** action that opens `Form('Security', 'GroupManage')`, a static text line describing it, and a trigger that runs it. That is the one user-visible consequence of the whole cluster: a user who opens the sample's setup form and presses **Groups** gets a failure. It goes with the forms.

**The second arm is now one document, not two.** `GroupRightBrowse.dfd` is in the cluster above, so only `RoleRightBrowse.dfd` survives to be edited. Its `<search bop:name="MainSearch">` carries `title="Search"`, `document="Derive('Security.RoleRights', 'OrderBrowse', …)"` and `lookupcolumnname="OrderName"`. `ISearch` in `src/client/Frontend.Client/ElementInterfaces.cs` publishes exactly one property, `TitleAlignment`, and `Search` in `src/windows/Frontend.Client.Windows/Search.cs` adds none - the titles a search box shows are its `searchcolumn` children's own `title` attributes, which this document has and keeps. So the client has always dropped these three with a `Member (…) not found` line in its error list and opened the form with an uncaptioned search box, on .NET Framework exactly as on .NET 10. Removing them changes the error list and nothing else.

`RoleRightBrowse.dfd` is live, unlike the Group forms: `RoleBrowse.dfdx` has a **Rights...** action that opens it, and `RoleBrowse` is one of the library's three entry points (`libraries/Security/Documents/EntryPoints.txt`).

### Alternatives rejected

- **Restore the Group tables** (the plan ticket's option 3). The engine's security model is users, roles and rights; groups were taken out of it. Restoring them is a feature with no requester, and it would be a change to `Security.d4` and to the engine catalog, not to four documents.
- **Keep the documents as a record of an intended feature** (option 2). The record is cheaper as the migration-note entry below plus git history, and keeping them costs four permanent test exclusions that each assert only that a broken document is still broken.
- **Give `search` the three properties it is named with.** `ISearch` is a compatibility surface and a client node's property set is not grown to make one decade-old document's hand-editing retroactively meaningful. Nothing wants a captioned search box: every other `<search>` in the repository, `GroupManage.dfd`'s included, omits `title`.
- **Give the search box a caption some supported way.** There is none, and a form whose search box has looked like every other search box for a decade needs no new one.

## Where the tree records these documents today

Four places, each of which drains itself when a document goes. All four are asserted *both ways*: an entry naming a document that now loads, or that is no longer there, fails its own case - so none of these is optional.

- `tests/DAE.Server.Tests/FormCustomizationTest.cs` - `Exclusions` holds `Security.GroupRoleBrowse` and `Security.GroupDeviceUserBrowse` with their `Unknown identifier` texts. `EveryCustomizationIsAccountedFor` fails on an exclusion that names no customization of a carried library, which is what each becomes once its file is gone.
- `tests/UI.Tests/FormDocumentNodeTreeTest.cs` - `_exclusions` holds `GroupRightBrowse.dfd` and `RoleRightBrowse.dfd` with the three `Member (…) not found` texts, and `TheCorpusIsTheSizeItWas` asserts the corpus counts: `ExpectedFormCount = 54` and `ExpectedCustomizationCount = 26`. Measured 2026-12-12 the tree holds exactly 54 `.dfd` and 26 `.dfdx`, so after this change they are **52** and **24**.
- `tests/UI.Tests/FormDocumentRoundTripTest.cs` - `_differences` holds both Security `.dfd` files, but for an unrelated reason: each gains `usenaturalmaxwidth="False"` on its grid from a node default. That reason still holds for `RoleRightBrowse.dfd`, so **its entry stays**; `GroupRightBrowse.dfd`'s goes with the file, and `TheRecordedDifferencesNameDocumentsThatAreStillThere` fails if it does not.
- `docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md` - its one entry names both documents and all three attributes as the shipped example of content a designer save used to delete. The designer fix it records stands; the present-tense clause about what the documents name does not.

Two comments in `FormDocumentRoundTripTest.cs` also become untrue, and they are the ones a later reader would trust: the comment on `serializer.UnreadContent = deserializer.UnreadContent;` in `SurvivesADesignerSave` (around line 322) says "without this line the two Security documents below lose the three attributes their search element names", and the `<remarks>` on `ASaveGivesBackWhatTheLoadCouldNotRead` (around line 356) says "the only two documents that load lossily - the two `libraries/Security` browse forms above". After this change **no document in the corpus loads lossily**, and that synthetic case is the only thing proving a save gives unread content back. That is a deliberate consequence, not a gap: the synthetic probe is the better test of it anyway, covering an unknown element, a nested unknown element, an unknown attribute and a dangling object reference, where the two real documents only ever covered one attribute kind.

Nothing else in the tree names these documents. Checked 2026-12-12: `EntryPoints.txt` lists only `UserBrowse`, `RoleBrowse` and a derived right browse; `Main.dfd` offers users, roles and a password change; `Security.d4l` names no documents; the installer harvests the library folders rather than naming files (`installer/msi/Files.wxs`); and `src/` opens none of them by name.

## Edge cases & interactions

- **The sample's trigger must go with its action.** `Setup.dfd`'s `<trigger action="ShowFormAction">` refers to the `showformaction` by name. Deleting the action and leaving the trigger makes the document report `A referenced object (ShowFormAction) is not found` - which would turn a document that deserializes cleanly today into one that does not, and fail `FormDocumentNodeTreeTest.Deserializes`. Delete the `showformaction`, the `statictext` that describes it and the `trigger`, all three. **Do not renumber** the remaining `ShowFormAction1`/`ShowFormAction2`, `Trigger1`/`Trigger2` or `StaticText1`/`StaticText2`/`StaticText3` names: a `bop:name` is an identity the document's own references use, and renumbering would be churn in a file this ticket has no other reason to touch. Verified by inspection of the file: no other element refers to the three being removed. Leave the sample's two spelling mistakes in the surviving text alone.
- **Byte-level hygiene on the two documents that are edited.** `RoleRightBrowse.dfd` and `Setup.dfd` both hold ASCII bytes with CRLF line endings and no byte-order mark, while declaring `encoding="utf-16"` in their XML declaration (measured 2026-12-12). Edit the attribute and element text in place; do not rewrite either file through an XML writer, do not change the declaration, and do not normalize line endings. `FormDocumentCorpus` and the product both read these files as text through a `StreamReader` precisely because the declaration is wrong, so a file re-encoded to match it would stop being readable.
- **`FormDocumentNodeTreeTest._exclusions` becomes empty.** Keep the dictionary and `TheCorpusIsTheSizeItWas`'s `Is.SubsetOf` check on it - the mechanism is three lines and the next stale document in a shipped library will want it - and rewrite its `<remarks>` to say that every document in the corpus deserializes cleanly today and what an entry would be for. Delete `_searchMemberErrors` and `SearchMemberReason`, which have no other reader.
- **The two corpus counts are asserted, not derived.** Changing the files without changing `ExpectedFormCount` and `ExpectedCustomizationCount` fails `TheCorpusIsTheSizeItWas` - which is the guard working. Re-count rather than trusting the arithmetic above: `find . -path ./artifacts -prune -o -name '*.dfd' -print | wc -l` and the same for `*.dfdx`.
- **Editing an existing migration-note entry re-keys it.** `tools/docs-migration-notes/pages.tsv` keys each entry by the first 12 hex digits of the SHA-1 of its `Change` cell, so the past-tense edit to the `saving-in-the-designer.md` entry makes `check_notes.py` report `entry text has changed under key …` with the new key; update that line's key rather than re-deciding its page. The new entry needs a `pages.tsv` line of its own, whose key comes from the `Look for cell is filled but no … line assigns it a page` finding of the same run.
- **The page has room.** `docs/migration-notes/forms-and-the-windows-client.md` measured 2,952 words of its 4,000-word cap on 2026-12-12, so the new entry needs no split. Re-measure with `python tools/docs-size-check/check_size.py --limit 0` rather than trusting that figure.
- **`Security.d4` and the library's upgrade scripts are out of scope and stay as they are.** The commented-out `AddUser_Group` reference at `Security.d4` line 87 is the evidence this ticket's prose rests on, and `libraries/Security/Upgrades/Upgrade.2.0.5.d4`, `2.0.7.d4`, `2.0.10.d4` and `2.0.11.d4` still create the whole Group feature as part of upgrading a 2.0.x library. Those are D4 remnants of the same removal at a different site, with a different question behind them (what becomes of an upgrade path to a version nobody can be on), and they are owned by `debt-security-upgrade-scripts-still-create-removed-group-tables` in `backlog/`. Do not touch them here; the migration-note entry below is where a reader is told the forms went.
- **Derivation is not affected.** `Security.Group` is not a table variable, so it is not one of the surfaces `FrontendDerivationGoldenTest` derives, and no golden file names it. Verified by grep.

## Tests

**No new test.** Every behaviour this ticket changes is already asserted by a corpus pass whose exclusion list drains - removing four exclusion entries and correcting two counts *is* the test change, and it makes three existing passes strictly stronger: all five of the Security library's remaining customizations must now load through a real server, and all 52 form documents must now deserialize with no errors at all. A new test here would assert that a deleted file is deleted.

Targeted runs for this ticket (implement stage: these and nothing wider):

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FormDocumentRoundTripTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~FormDocumentCorpusTest"
python tools/docs-migration-notes/check_notes.py
python tools/docs-size-check/check_size.py
```

`FormDocumentCorpusTest` is in the second filter because it is the pass that walks and parses every document in the tree, so it is where a mistyped deletion or a mangled edit shows up first.

## The migration-note entry

One entry, on `docs/migration-notes/forms-and-the-windows-client.md`, status `done`, covering the whole change - the deletion and the attribute removal are one change to one library's documents, and the record puts one entry on one page. Suggested `Change` text to start from, not to copy blindly:

> **The Security library no longer ships the four form documents for managing user groups**: `GroupManage`, `GroupRightBrowse`, `GroupRoleBrowse` and `GroupDeviceUserBrowse`. None of them could be opened on 3.1 either. They are the user interface of a security concept the engine does not have - there is no `Groups` or `GroupParentGroups` table, no `GroupName()` operator and no `Security.Group`, `Security.GroupRole` or `Security.GroupDeviceUser` view - so loading one failed with `Unknown identifier`, and the shipping sample's **Groups** button, which opened the first of them, is gone with them. Separately, `RoleRightBrowse` no longer names `title`, `document` and `lookupcolumnname` on its `search` element; the search element has no property for any of the three, so the client dropped them with a `Member (…) not found` line in its error list and opened the form with an uncaptioned search box. The form looks exactly as it did and the three lines are gone from the error list.

`Look for`: `` `GroupManage`, `GroupRightBrowse`, `GroupRoleBrowse`, `GroupDeviceUserBrowse`, `Security.Group` `` - the document names an application's own form would contain in a `Form('Security', …)` call, and the catalog name its D4 would contain.

`What to do`: nothing for an application that does not name them. An application whose own forms or D4 name one of these documents or `Security.Group` was already failing wherever it did; it has nothing to migrate to, the feature having no replacement, and its own copy of a deleted document can be taken from git history if it wants to keep it.

## TODO

- Delete `libraries/Security/Documents/GroupManage.dfd`, `GroupRightBrowse.dfd`, `GroupRoleBrowse.dfdx` and `GroupDeviceUserBrowse.dfdx`.
- In `samples/Sample.Shipping/Documents/Setup.dfd`, delete the `showformaction bop:name="ShowFormAction"` that opens `Form('Security', 'GroupManage')`, the `statictext bop:name="StaticText1"` that describes it and the `trigger bop:name="Trigger"` that runs it. Leave every other name as it is.
- In `libraries/Security/Documents/RoleRightBrowse.dfd`, delete the `title`, `document` and `lookupcolumnname` attributes from `<search bop:name="MainSearch">`, leaving its `source`, `hint` and `bop:name` and both `searchcolumn` children untouched.
- In `tests/DAE.Server.Tests/FormCustomizationTest.cs`, remove both `Exclusions` entries and the comment above them. The dictionary is left empty with its `<summary>` intact.
- In `tests/UI.Tests/FormDocumentNodeTreeTest.cs`, remove both `_exclusions` entries, delete `_searchMemberErrors` and `SearchMemberReason`, rewrite the `<remarks>` on `_exclusions`, and set `ExpectedFormCount` and `ExpectedCustomizationCount` to the re-counted values.
- In `tests/UI.Tests/FormDocumentRoundTripTest.cs`, remove the `GroupRightBrowse.dfd` entry from `_differences` with the comment that belongs to it, keep the `RoleRightBrowse.dfd` entry, and correct the two comments named above so that neither claims a corpus document loads lossily.
- Add the migration-note entry to `docs/migration-notes/forms-and-the-windows-client.md` and its line to `tools/docs-migration-notes/pages.tsv`.
- Make the minimal past-tense correction to the entry on `docs/migration-notes/forms-and-the-windows-client/saving-in-the-designer.md`, so that it still records what the designer save used to delete without claiming the two documents still name those attributes, and update that entry's `pages.tsv` key from the `check_notes.py` finding.
- Build, run the targeted tests and both document checks, and list the filters used in the handoff.
