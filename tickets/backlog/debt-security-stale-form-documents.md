description: Four form files shipped with the security library are wrong: two are for a feature that was removed years ago and cannot be opened at all, and two ask their search box for things a search box does not have, so it opens with no caption. Decide whether to fix them, delete them, or restore what they were for.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/Security/Documents/GroupRoleBrowse.dfdx, libraries/Security/Documents/GroupDeviceUserBrowse.dfdx, libraries/Security/Documents/GroupRightBrowse.dfd, libraries/Security/Documents/RoleRightBrowse.dfd, libraries/Security/Documents/Security.d4
repro: verified
severity: cosmetic
likelihood: normal-use
tradeoffs: Deleting or editing files in a shipped library is a visible change to a library's contents, and someone's application may list, copy or customize them; leaving them costs nothing but two exclusion lines in tests, and the unlabelled search box has evidently bothered nobody for a decade.
----
## What happens

`libraries/Security/Documents/` holds eleven customized form documents (`.dfdx`). Two of them cannot be opened:

- `GroupRoleBrowse.dfdx` — its ancestor expression names `Security.GroupRole`
- `GroupDeviceUserBrowse.dfdx` — its ancestor expression names `Security.GroupDeviceUser`

Neither table variable exists. Loading either through `Frontend.LoadAndProcess` fails with `Unknown identifier "Security.GroupRole"` (verified 2026-11-21 on a server with the `Security` library registered). The other nine load and work.

The library once had a `Group` concept: `libraries/Security/Documents/Security.d4` line 87 still carries a commented-out `reference AddUser_Group { Group_Name } references Group { Name }`, and nothing in the library creates a `Group`, `GroupRole` or `GroupDeviceUser` table. So the two documents are leftovers of a feature that was taken out and they have presumably been broken since.

## The decision

Someone has to choose between:

1. **Delete both documents.** The honest option if groups are gone for good. It changes a shipped library's contents, which is why this is a ticket rather than an incidental fix.
2. **Keep them, as a record of an intended feature.** Then the derivation and customization tests have to keep excluding them by name, which they already do.
3. **Restore the `Group` tables**, if role groups are still wanted. That is a feature, not hygiene, and would be its own ticket.

Option 1 is the recommendation unless the owner knows groups are coming back.

## Where they are excluded today

`test-frontend-document-corpus` (implement) carries both files in the exclusion list of its "every `.dfdx` loads" test, with this slug as the reason, and will fail if either starts loading. If option 1 is taken, that exclusion goes with them.

## A second arm: two forms whose search box asks for properties it does not have

Found 2026-11-29 while planning `ui-windows-client-assembly`, which deserializes every form document in the repository into a node tree. Two documents are the only ones in the whole tree that do not deserialize cleanly:

- `GroupRightBrowse.dfd`
- `RoleRightBrowse.dfd`

Each has a `<search>` element carrying three attributes the search element has no property for - `title`, `document` and `lookupcolumnname` - so each reports three errors of the form *Member (title) not found for class (Alphora.Dataphor.Frontend.Client.Windows.Search)*. The client does not fail on these: it collects them, shows them in its error list, and opens the form with the three attributes silently dropped. The visible effect is a search box with no caption. `document` and `lookupcolumnname` are properties of the *lookup* elements (`quicklookup`, `fulllookup`) rather than of `search`, so whoever wrote these two was hand-editing or working from another element's documentation. Nothing about this is new on .NET 10 - the three attributes have been dropped since the documents were written.

The decision has the same shape as the one above: delete the three attributes from both documents (the honest option, and it makes the forms deserialize clean), or give the search box a caption by some supported means if an uncaptioned one is wrong, or leave them and keep the exclusion. Deleting the attributes is the recommendation - they do nothing today, so removing them changes no behaviour, only what the error list says.

`FormDocumentNodeTreeTest` in `tests/UI.Tests` (added by `ui-windows-client-assembly`) carries both documents and all three error texts in its exclusion table with this slug as the reason, asserted both ways: fix the documents and that test fails until its entries go with them.
