description: The visual form designer used to delete the parts of a screen it could not read the next time anyone saved that screen; it now writes them back untouched, exactly where they were. Two ways of working are still lossy and are held by a follow-up ticket: designing a screen that is already running, and copying a piece of a screen and pasting it.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Base/BOP/UnreadContent.cs, src/engine/Base/BOP/Deserializer.cs, src/engine/Base/BOP/Serializer.cs, src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/FormDesigner/CustomFormDesigner.cs, tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/UI.Tests/FormCustomizationSaveTest.cs, docs/migration-notes/forms-and-the-windows-client.md, docs/migration-notes/extensions-user-interface.md, docs/architecture/frontend.md, docs/modernization-plan.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# A designer save writes back everything the load read - landed

A form document's loader is lenient on purpose: an element whose class is not in the node-type table, an attribute no node has a property for, and an attribute naming an object the document does not contain are each reported in the Errors/Warnings pane rather than refused, so that a form still opens. But none of them was in the node tree the load built, and that tree was all a save had to write from - so the next save in the form designer deleted that content out of the document for good, saying nothing. The case that cost most: open a form belonging to a library whose own assembly is not loaded in the session, press *Save*, and that library's own elements were gone from its own form.

A save now writes every one of them back where it was. What the load reports is unchanged, and remains the only thing that tells an author something in a form is not understood here; nothing new is said at save time.

## How it works

`BOP.UnreadContent` (`src/engine/Base/BOP/UnreadContent.cs`) holds, against each object instance, the attributes and the positioned child elements of that instance's element which the deserialization could not read. It is a `ConditionalWeakTable`, so the keying is reference identity and a node the user deleted is simply never visited by the serializer - its unread content is never written, and never resurrected. Everything put in is cloned, because the document being read is transient.

`Deserializer` creates one per `Deserialize` call, as it clears `Errors` per call, and records at three sites: the attribute loop's `catch`, the child-element loop's `catch` with the element's index among its siblings, and `EndFixups` for a reference that never resolved - the last only after the retry, so a name that did resolve is not recorded.

`Serializer` has a settable `UnreadContent`, null by default, and writes it back at the very end of an instance's own element: an attribute only if no attribute of that name was written, and each element inserted at its recorded index in ascending order, which is the arithmetic that puts two unknown siblings back in the right places. A serializer that is not handed a store behaves exactly as it did, which is what leaves every other BOP caller - `.d4l` library descriptors, the instance configuration, the connection alias list, the conveyors - untouched by this change.

`FormDesigner` keeps the store against the host it was read into, and `RequestSave` (ordinary and customization) hands it to the serializer. Keying by host rather than clearing on each path that attaches one is deliberate, and is what gets the live-designer entry points right without a clear that would, on a customization, turn a drop into a deletion.

Three losses, all three now restored in place: an element whose class is not in the table at any depth, an attribute no node has a member for, and an attribute naming an object the document does not contain. Two shipped documents were losing content this way, `libraries/Security/Documents/GroupRightBrowse.dfd` and `RoleRightBrowse.dfd`, whose `search` element names `title`, `document` and `lookupcolumnname`; those three survive a save now.

The implement stage is commit `ticket(implement): bug-form-designer-save-drops-what-it-could-not-load`. What an application or an extension can notice is on [the forms page](../../docs/migration-notes/forms-and-the-windows-client.md) and [the user-interface extensions page](../../docs/migration-notes/extensions-user-interface.md) of the migration notes; the rule itself is in [the frontend architecture page](../../docs/architecture/frontend.md).

## What is still lossy

`bug-live-form-designer-save-drops-what-it-could-not-load` in `backlog/` holds both remaining paths, and the review added the second of them: the **live designer**, attached to a host the running client loaded rather than a document the designer read, and **copy and paste inside the designer**, which serializes an element without the store and reads it back into a new object. A `NOTE:` at `FormDesigner.Open(IHost)` points there.

## Review findings

The implement diff was read first, then the handoff; its unmeasured claims were re-measured rather than taken.

### Fixed in this pass

- **The customization save had no automated cover, and the handoff said it needed "a server and a window".** It needs neither: the half that matters is `Inheritance.Diff` over the serialized content, which takes two XML documents. This is the worst failure mode in the whole ticket - for a `.dfdx`, serializing less than the merged ancestors hold does not write less, it writes `bop:default-<name>="True"`, which `Inheritance.MergeAttrs` acts on by **deleting** that attribute from the ancestor's own content on every later load. `tests/UI.Tests/FormCustomizationSaveTest.cs` reproduces `CustomFormDesigner.RequestSave`'s four steps over an ancestor carrying both an unreadable attribute and an unknown element, and asserts that the delta carries no deletion marker and that merging it back leaves both in place, undoubled. Mutation-checked: with the one line that hands the serializer the store removed, the delta carries `default-notarealattribute` and the case fails - so the comment that line now carries is held by something.
- **A comment in `Deserializer` stated a reason that is false.** The child-element `catch` said one record covers the whole subtree "because the two failures that reach here - an unregistered class and `UnableToConstruct` - both happen before any of the element's own children are read". At least two more failures reach it, and both happen *after* the child's own children have been read: no default list to add to, and a list that refuses the item - a form interface refusing a second element node is the live example. The conclusion holds, but for a different reason, which the comment now gives: a child that threw is never added to this instance's list, so nothing under it is reachable from the root and the serializer never visits it. Worth knowing for a second reason: that refused-item case means a document with a second element child under `<interface>` now keeps it, where a save used to delete it.
- **An unverifiable measurement claim.** `Serializer`'s attribute guard said "Measured today the two cannot collide", which tells a later reader nothing - which day, and measured how. It now says what is true without claiming a measurement: an unread attribute gives way to one the serializer wrote, which is the same text the save produced before this content was kept at all.
- **The plan's own WS6 row still said this bug was filed rather than fixed** - the section this ticket's `architecture:` names. Updated in that row's established "has since landed" style, naming the live designer as the path that is left.
- **`docs/architecture/frontend.md` now names the two passes that hold the rule**, as that page does for the node-tree rule above it.

### Found, and filed as an arm rather than a ticket

- **Copy and paste inside the designer loses the same content.** `DesignerNode.CopyToClipboard` (`DesignerNode.cs:127`) serializes a form element with a serializer nobody hands the store to, and `PasteFromClipboard` reads it back into a new object whose own unread content dies with the method's deserializer. So an element copied in the designer silently arrives without the parts this session could not read. Nothing the document already held is destroyed - the element copied *from* keeps its own content - so what is lost is the fidelity of a copy, a weaker case than the live designer and the same class of cause: the content cannot travel because the objects being written are not the ones this designer read. Appended as a second arm to `bug-live-form-designer-save-drops-what-it-could-not-load`, whose scope note claimed the live designer was "the one remaining site" and is corrected. The copying drag has the same shape and will lose the same content once `bug-duplicating-a-node-in-the-form-designer-fails` makes that gesture work at all.

### Checked, nothing found

- **The index arithmetic for restored elements is exact, not approximate, for a save with no edits.** Walked by hand over five layouts - unknown first, last, between two knowns, two unknowns adjacent, every child unknown: at the moment the j-th unknown is inserted the node holds exactly the children the document had before it, so its recorded absolute index is still its position. The implementer's own mutation check - append instead of insert - fails the case, so the ordering is pinned.
- **Repeated saves are idempotent.** Both `UnreadContent.Add` and the write-back clone, so a serialization never mutates the store; a second *Save* produces the same document as the first. `Inheritance.Diff` mutates the content and the ancestor it is given, neither of which is the store.
- **Every other BOP caller is inert.** `Settings`, `Schema/Library`, `InstanceManager`, `AliasManager` and `Conveyor`'s long-lived serializer never set the property. Covered by running their fixtures, not only by reading them.
- **The host-keyed store is right on every path that attaches a design host** - the two `RequestLoad`s, `New()`, `InternalNew`, both `Open(IHost)`s, `New(IHost)`, `CustomFormDesigner.New(Ancestors)` and `SetDesignHost(null, ...)` at dispose. The `_unreadContentHost != null` half of the guard is what stops a disposed designer's null host matching a null `DesignHost`.
- **Both unmeasured claims in the handoff hold.** No `.dfd`, `.dfdx`, `.d4l` or `.dnt` document in the tree contains `bop:typeof-` at all, and all four `PublishDefaultConstructor` signatures take a value type - three a `SourceLinkType`, one a `System.String` - so the `NOTE:` in `ConstructInstance` is about a path that cannot be reached today.
- **A restored attribute in a third namespace would come back under a generated prefix** rather than its own, the expanded name being all XLinq keeps. Unreachable: the only prefixes any form document in the tree uses are `bop` and `ibop`.
- **The written-back content does not confuse the inheritance machinery.** `Diff` skips a child with no `bop:name` and matches a named one by name, so a restored element produces no spurious addition; and because the content's children are now at the same positions as the ancestor's, it produces fewer spurious `ibop:order` attributes than before, not more.

### Considered and not filed

- `list.Add(ReadObject(...))` leaves the constructed child undisposed when the list refuses it. Pre-existing, outside this diff, and the element itself is at least no longer deleted from the document.
- `WriteUnreadContent` runs outside the serializer's per-member `try`, so a throw there would escape `Serialize` rather than land in `Errors`. Nothing reflective happens in it, the duplicate-name throw is guarded and `AddBeforeSelf` is given a parented element, so there is no reachable throw to catch.

### Tripwires

None recorded. The two conditional concerns already sit as `NOTE:`s at their sites from the implement stage - the constructor-argument path in `ConstructInstance`, re-measured above, and the approximate position of a restored element once the tree has been edited - and nothing new in this pass was conditional rather than either fixed or filed.

### Tests

One added, `FormCustomizationSaveTest` above; none cut. The implement stage's one new case is the reproduction the project's testing rule asks for, and its two changed corpus entries are the fix showing up in the record rather than a restatement of the implementation.

## Validation run

```
dotnet build Dataphor.slnx                                                            # 0 errors
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~DesignerRegistrationTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~FrontendClientEditorAttributeTest|FullyQualifiedName~ClipboardActionTest"
                                                                                      # 135 passed
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~InstanceConfigurationTest|FullyQualifiedName~InstanceManagerTest|FullyQualifiedName~ConveyorTest|FullyQualifiedName~AliasManagerTest"
                                                                                      # 144 passed
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FrontendClientSerializationTest"
                                                                                      # 114 passed, after this pass's own changes
python tools/docs-migration-notes/check_notes.py                                      # 271 entries, 0 errors
python tools/docs-size-check/check_size.py                                            # 45 files, 0 over the limit
python tools/docs-link-check/check_links.py                                           # 4174 links, 0 errors
```

One ring wider than the implement stage's set, run once: the designer and serialization fixtures of `tests/UI.Tests`, and in `DAE.Server.Tests` every other reader and writer of a BOP document - the instance configuration and manager, the alias list's conveyors, the customization merge and diff, the form corpus. No pre-existing failures surfaced, so no `.pre-existing-error.md` was written.
