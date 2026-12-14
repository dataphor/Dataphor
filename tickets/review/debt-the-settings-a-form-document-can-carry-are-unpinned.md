description: The list of settings each kind of screen element accepts is now written down in a checked-in file that a test compares against, so a setting appearing or disappearing shows up as a reviewable change instead of passing unnoticed.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/FormDocumentSettingsInventoryTest.cs, tests/goldens/form-document-settings.txt, src/engine/Base/BOP/Serializer.cs, src/engine/Base/BOP/Persistence.cs, docs/migration-notes/extensions-user-interface.md, tools/docs-migration-notes/pages.tsv, AGENTS.md, docs/contributing/build-and-test.md
----
## What landed

`tests/goldens/form-document-settings.txt` is new: **1,054 rows over the 70 entries of the shipped node-type table and 215 distinct setting names** - 979 written as XML attributes, 72 as child-element collections, 3 inline. One case, `FormDocumentSettingsInventoryTest.TheInventoryIsEverySettingAFormDocumentCanCarry` in `tests/UI.Tests`, generates the set by reflection and compares the file with it character for character, reporting settings gained and settings lost. `DATAPHOR_UPDATE_FORM_DOCUMENT_SETTINGS=1` rewrites it and **always fails**, as the four update variables before it do; its failure message says to read the diff and ask of each setting whether a document should be able to hold it, not to rerun.

The row is tab separated: node type, setting as a document spells it, how it is written (`attribute` / `element` / `inline`), the declared type behind it. The shape is left open at the end for `debt-node-defaults-are-unchecked`'s fifth column, and both the header and the fixture's remarks say so.

**The publish rule is asked of the product, not restated.** `BOP.Serializer.GetPublishMethod` and `BOP.Serializer.BuildConstructorParamSources` were private instance methods using no instance state and are now `public static`, with the serializer calling the same code from the same places. A third member had to move with them: `Persistence.IsValueType`, which `GetPublishMethod` decides half of, is now `protected static` (it was `protected` instance - a derived class's `IsValueType(type)` call compiles unchanged, so all six in-assembly call sites are untouched). All three are in one migration-note entry on `docs/migration-notes/extensions-user-interface.md`, with its `pages.tsv` line; `python tools/docs-migration-notes/check_notes.py` reports 0 errors and `python tools/docs-size-check/check_size.py` 0 pages over the cap (that page is at 3,728 of 4,000 words).

The one half of the rule the sweep still spells for itself is the **member set** - `type.FindMembers(Property | Field, Instance | Public, …)`. `Serializer.GetMembers` is private and caches per serializer instance, so there was nothing to promote without changing how a serializer caches, which the ticket did not ask for. Parked as a `NOTE:` at the site in the fixture.

### The decision worth reviewing first

The ticket said to expand the three inline members (`frame.sourcelink`, `notebookframepage.sourcelink`, `showformaction.sourcelink`). **All three are declared `SourceLink`, which is abstract**, so expanding only the declared type yields `sourcelink.source`, `sourcelink.targetsource`, `sourcelink.name` and `sourcelink.children` and nothing else - while the repository's own documents contain `sourcelink.masterkeynames` (29 times), `sourcelink.detailkeynames` (29) and `sourcelink.attachmaster` (2), every one of them declared by `DetailSourceLink` alone. Declared-type-only expansion would therefore have left the file silent about exactly "the one part of the format most likely to be got wrong by hand" the ticket warned about. So `ExpandInline` expands the declared type where it is concrete **and every concrete class in the table's own assemblies assignable to it**; rows are a set, so members two concrete classes share appear once. Guarded: a declared type with no concrete class, or with more than `InlineTypeLimit` (8) of them, is reported as a problem rather than expanded, and a type already on the expansion chain is reported rather than recursed into. This is a reading of "Expand them", not a literal transcription of it - if the reviewer reads it differently, the whole decision is in `ExpandInline` and its remarks.

### Guards

- Every table entry swept (`NodeTypesSwept` against `NodeTypes.Count`, with an entry that resolves to no class reported by name).
- At least one setting per node type. `session` has exactly one (`helpfilename`) and `module` two, which is the floor.
- `(element, setting)` described more than one way is reported. Note this is a **conflict** check and not a plain duplicate check: the inline expansion produces identical rows by construction, so identical rows are deduplicated in the render and only rows that *disagree* about how a setting is written or what type is behind it are a failure. Two sources of a real conflict exist - a member shadowed with `new` in a derived class, which `FindMembers` returns twice and a save would write twice, and two concrete classes of one inline member declaring the same setting differently. Neither occurs today.
- `session` is swept like any other entry although it is no node; `NodeTypeRegistrationTest._entriesThatAreNotNodes` stays the one place that fact lives and is asserted both ways, and the sweep's remarks cite it rather than re-deciding it.

### Tests

| Test | What it verifies |
|---|---|
| `FormDocumentSettingsInventoryTest.TheInventoryIsEverySettingAFormDocumentCanCarry` | The settings the Frontend client's own classes publish for each entry of the shipped node-type table are exactly what `tests/goldens/form-document-settings.txt` says, character for character - so a member added to or removed from a node class is a reviewable diff rather than a silent change to the form document format. Carries the sweep's soundness guards above. |

No test for the three promoted members: a method moved from private to public static with the caller delegating to it is what the compiler checks. No corpus cross-check case either - see the gap below.

## How to validate

Build, then:

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentSettingsInventoryTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FrontendClientSerializationTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~RegisteredClassInventoryTest|FullyQualifiedName~AliasManagerTest"
```

Useful things to try by hand:

- **Make the file wrong and read the failure.** Delete a row, or change a type in one, and check the message names the setting gained or lost rather than a character offset.
- **Add a public writable property to a node class** (`Alphora.Dataphor.Frontend.Client.Windows.TextBox`, say) and confirm the case fails naming it as a setting the file does not have - that is the whole value of the pass.
- **Regenerate and diff**: `DATAPHOR_UPDATE_FORM_DOCUMENT_SETTINGS=1 dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentSettingsInventoryTest"` must rewrite the file byte for byte identically and still fail.
- **The golden tree's conventions**: the file is LF with no byte-order mark (`git check-attr text eol` reports `eol: lf`) and sits at `tests/goldens/`, deliberately *not* under `tests/goldens/frontend/`, which `FrontendDerivationGoldenTest` enumerates recursively and would fail over a stranger.

## Known gaps, honestly

- **The corpus cross-check is by hand and nothing re-runs it.** The golden and a short sweep that wrote it would agree with each other, so the first generation needed outside evidence. It got some: every one of the 351 (element, attribute) pairs in the repository's 52 form documents was checked against the generated file, and all 351 are in it - with `interface` mapped to `forminterface`, its class carrying `[PublishAs("Interface")]`. That check was deliberately **not** committed as a second case: the ticket scoped verification to the found-everything guards, and `FormDocumentNodeTreeTest` already reports a document attribute that resolves to no member. If the reviewer wants it permanent, `FormDocumentCorpus.EnumerateForms()` already enumerates the documents and the mapping needs only the `[PublishAs]` read; watch out for `bop:`-prefixed attributes other than `bop:name`, which are BOP directives about a member rather than settings of their own.
- **The member set is a second spelling of half the rule** (the `NOTE:` above). A change to `Serializer.GetMembers` - a non-public member, another member kind - leaves this file holding the old answer with nothing to say so.
- **A `[DefaultValue]` means a setting is written only when it differs**, so a row here says a document *may* carry the setting, never that it does. `ShouldPersist` is not consulted and could not be without an instance; `debt-node-defaults-are-unchecked` is the ticket that constructs one.
- **The check cannot tell an authorable setting from run-time state.** Written at length in the fixture's remarks, because a reader who over-trusts this file is worse off than one who has none: it would have reported none of the four members `FormSaveRuntimeStateTest` holds as defects.
- **The `[PublishAs]` note in the header is about the save side.** `<interface>` is what a save writes for a `forminterface`; the table has no `interface` entry and a load never resolves the root element name at all (`docs/architecture/frontend.md` carries that explanation). The header says the element name here is the table's and that the tag can differ, which is accurate, but it is worth a second pair of eyes that it cannot be misread as a mapping claim.
- **Documentation touched beyond the fixture**: `AGENTS.md` ("six remaining variables" → seven, plus the fifth update-variable paragraph) and `docs/contributing/build-and-test.md` ("Four passes" → five, plus a table row). `tools/docs-migration-notes/README.md`'s record count was already stale (345 entries over 34 pages) and is now re-measured at 351 over 35.
