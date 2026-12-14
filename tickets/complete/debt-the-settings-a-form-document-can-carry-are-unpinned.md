description: The list of settings each kind of screen element accepts is now written down in a checked-in file that a test compares against, so a setting appearing or disappearing shows up as a reviewable change instead of passing unnoticed.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/FormDocumentSettingsInventoryTest.cs, tests/goldens/form-document-settings.txt, src/engine/Base/BOP/Serializer.cs, src/engine/Base/BOP/Persistence.cs, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv, AGENTS.md, docs/contributing/build-and-test.md
----
## What landed

`tests/goldens/form-document-settings.txt` is new: 1,054 rows over the 70 entries of the shipped node-type table and 215 distinct setting names - 979 written as XML attributes, 72 as child-element collections, 3 inline. One case, `FormDocumentSettingsInventoryTest.TheInventoryIsEverySettingAFormDocumentCanCarry` in `tests/UI.Tests`, generates the set by reflection and compares the file with it character for character, reporting settings gained and settings lost. `DATAPHOR_UPDATE_FORM_DOCUMENT_SETTINGS=1` rewrites it and always fails, as the four update variables before it do; its failure message says to read the diff and ask of each setting whether a document should be able to hold it, not to rerun.

The row is tab separated: node type, setting as a document spells it, how it is written (`attribute` / `element` / `inline`), the declared type behind it. The shape is left open at the end for `debt-node-defaults-are-unchecked`'s fifth column, and both the header and the fixture's remarks say so.

The publish rule is asked of the product rather than restated: `BOP.Serializer.GetPublishMethod` and `BOP.Serializer.BuildConstructorParamSources` were private instance methods using no instance state and are now `public static`, with the serializer calling the same code from the same places, and `Persistence.IsValueType` - which `GetPublishMethod` decides half of - is now `protected static`. All three are in one migration-note entry on `docs/migration-notes/extensions-user-interface.md`. The one half of the rule the sweep still spells for itself is the member set, because `Serializer.GetMembers` is private and caches per serializer instance; that is parked as a `NOTE:` at the site.

The inline members (`frame.sourcelink`, `notebookframepage.sourcelink`, `showformaction.sourcelink`) are expanded over the declared type where it is concrete and over every concrete class in the table's own assemblies assignable to it, because all three are declared `SourceLink`, which is abstract, and three of the four `sourcelink.` attributes the repository's own documents contain are declared by `DetailSourceLink` alone. A declared type with no concrete class, or with more than eight of them, is reported as a problem rather than expanded.

## Review findings

The implement-stage diff (`ticket(implement): debt-the-settings-a-form-document-can-carry-are-unpinned`) was read before the handoff summary.

### Checked

- **The sweep against what a save actually does**, member by member, against `Serializer.WriteMembers`: the `bop:name` test, the qualifier, the three publish methods, the recursion guard, the problem reporting. The decision the handoff asked to be reviewed first - expanding an inline member over its concrete classes rather than only its declared type - is right, and the evidence is in the file: without it the three `sourcelink` rows would be silent about `masterkeynames`, `detailkeynames` and `attachmaster`, which the repository's own documents carry 60 times between them.
- **Every figure in the handoff and the fixture's remarks, re-measured off the file**: 1,054 rows, 70 node types, 215 distinct settings, 979 / 72 / 3 by how they are written, LF with no byte-order mark. All correct. `session` has one row and `module` two, which is the stated floor.
- **Every cross-reference the remarks make**: `NodeTypeRegistrationTest._entriesThatAreNotNodes` is the single entry `session` and is asserted both ways; `docs/architecture/frontend.md` does carry the root-element explanation the header's `[PublishAs]` note leans on; `[PublishAs("Interface")]` is on `Form` (and on `FrameInterface`, which the table has no entry for); `[PublishDefaultList("Children")]` is on `Node`, so the header's "which `children` always is" holds for every node class.
- **The golden tree's stray-file rule**: `FrontendDerivationGoldenTest` enumerates `tests/goldens/frontend` only, so the new file sitting at the root of `tests/goldens/` is not a stranger in anybody's sweep. Nothing else enumerates that tree.
- **The documentation the change touched and the pages it should have touched**: AGENTS.md's update-variable paragraph, `docs/contributing/build-and-test.md`'s table and its "Five passes" sentence, the migration-note entry and its `pages.tsv` line, the re-measured record count in `tools/docs-migration-notes/README.md`. `python tools/docs-migration-notes/check_notes.py` reports 351 entries over 35 pages and 0 errors, which confirms that re-measured count; `python tools/docs-size-check/check_size.py` reports 0 pages over the cap. No architecture page owns this subject - the precedent, `tests/goldens/registered-classes.txt`, is documented the same way and in the same places - and no tracked file carries a test count this change would have made stale.
- **The update path**, which a passing run never exercises: with the variable set the case rewrote the file byte for byte identically (`git status` clean afterwards) and failed, naming the row count.

### Found and fixed in this pass

- **The duplicate-setting guard was blind to one real shape of member shadowing.** Measured with a reflection probe: `FindMembers(Property | Field, Instance | Public, ...)` returns a member shadowed with `new` **once** when its kind and declared type match the one it hides, and **twice** when either differs. The case's conflict check compares rendered rows, so it catches only the pair that disagrees about its declared type - but a *field* shadowing a *property* of the same type renders one identical row twice, the render deduplicates it, and nothing reports it, while a save would write that attribute twice and lose it into the serializer's error list rather than into the document. `CollectSettings` now counts the published member names of each type and reports a second one. No node class does this today - the five `new` members in the two Frontend assemblies are an indexer, two methods and `DBTextEdit.TabStop`, which is not a node class - so the guard is dormant, and the comments on both guards now say precisely which shape each one catches, in place of the handoff's broader claim that the conflict check covered shadowing.
- **The migration note overstated the source compatibility of the `IsValueType` change.** An unqualified `IsValueType(type)` inside a derived class does compile unchanged against a static method, but `this.IsValueType(type)` or `base.IsValueType(type)` does not (CS0176). The entry's action cell now says so, which is the difference between an extension author finding the problem in the note and finding it in a compiler error.

### Recorded as a tripwire, not filed

- **Nothing re-runs the evidence that the file is not short.** The file is written by the same walk that checks it, so the found-everything guards are the whole of what stands between a sweep that went short and a file that agrees with it. The outside evidence the first generation had was a one-time hand check of the 351 (element, attribute) pairs in the repository's 52 form documents. A `NOTE:` at the guards in `tests/UI.Tests/FormDocumentSettingsInventoryTest.cs` says that, and says what to do if the file ever has to be regenerated from scratch rather than diffed: cross-check against `FormDocumentCorpus.EnumerateForms()` again, with `[PublishAs]` as the only name mapping needed. Conditional on a from-scratch regeneration, so knowledge rather than queued work.

### Considered and not raised

- `bop:typeof-<member>` and `bop:default-<member>` are attributes a load accepts and a save never writes, so they are not in the file. That is the scope the header states - what a save publishes - and they are directives about a member rather than settings of their own, which the handoff already says.
- An `inline` row names no attribute a document can carry, and an `element` row does not enumerate the child element names that are legal under it. Both are stated in the file's header. Scope, not defects.
- `[DefaultValue]` means a row says a document *may* carry a setting, never that it does. `debt-node-defaults-are-unchecked` owns that question and this file's row shape is left open for its answer.
- The member set being a second spelling of half the publish rule already carries its own `NOTE:`; promoting `Serializer.GetMembers` would change how a serializer caches, which this ticket did not ask for.
- 612 lines in the fixture is within this project's norm for a test file (five files in `tests/UI.Tests` are longer), so no split.
- No test was added or cut. The promoted members are a compiler-checked move with the caller delegating to them, and the guard this pass added lives inside the one case rather than beside it.

### Tests run

Build first (`dotnet build Dataphor.slnx`, 0 errors), then one ring wider than the implement stage, once:

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentSettingsInventoryTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~FormDesignerCopyNodeTest|FullyQualifiedName~ConfigurationUtilityStartupTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~RegisteredClassInventoryTest|FullyQualifiedName~AliasManagerTest|FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~EngineResourceTest"
```

139 passed in 13 s and 110 passed in 24 s. The fixtures added to the implement stage's set are the neighbours a regression in BOP serialization would show up in: the form-document node tree, the run-time-state pass, the designer's copy-node path, the instance-configuration startup pass, and the two other BOP users in the server test project. After the comment-only edits that followed, `FormDocumentSettingsInventoryTest` alone was rebuilt and rerun (passed), and run once with the update variable set (rewrote the file identically and failed, as designed). No part commands: the change is confined to three BOP members' visibility and one fixture, not to anything the whole suite goes through.

No pre-existing failures surfaced.
