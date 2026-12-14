description: The list of settings each kind of screen element accepts is part of the file format applications are written in, and nothing writes that list down. Write it down as a checked-in file a test compares against, so that a setting appearing or disappearing is something a reviewer sees.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/goldens/registered-classes.txt, tests/DAE.Server.Tests/RegisteredClassInventoryTest.cs, tests/UI.Tests/NodeTypeRegistrationTest.cs, tests/UI.Tests/NodeTypes.cs, src/engine/Base/BOP/Serializer.cs, libraries/Frontend/Documents/Windows.NodeTypes.dnt
difficulty: medium
----
## What is not written down

A form document is a list of elements and their settings - `<grid source="Main" />`, `<textbox columnname="Name" nilifblank="True" />`. Which settings each kind of element accepts is decided by reflection at run time: the save mechanism writes out every public member of the element's class that it decides is publishable, and the load mechanism accepts every one it can find a member for. **That set is the form document format**, which this project has declared a compatibility surface - an application's form documents are its source - and nothing in the repository writes it down.

`NodeTypeRegistrationTest` pins the *element names* both ways: all 70 entries of the shipped node-type table are checked in, so a name arriving or leaving is a reviewable diff. The settings those elements accept are the other half of the same surface and have no equivalent. A member added to a node class silently becomes a new attribute of the format; a member removed or renamed silently stops being one, and every document that used it stops loading that attribute - reported as a load error the author may never see, because the form still opens.

This is not hypothetical. The four defects this work item came from all reached documents because a member became publishable without anyone looking at it: `FormInterface.ErrorList` and `Source.Params` were published by accident of BOP checking `IList` before it checks whether a property can be written, which is the same mechanism that publishes a node's `Children`. A diff showing `errorlist` and `params` arriving as settings of the format is exactly the moment somebody asks "should a document be able to hold that?".

## What to build

The same shape `tests/goldens/registered-classes.txt` and `RegisteredClassInventoryTest` already use for the plug-in class names, which is this project's established answer to "write down a reflected set so a change to it is a diff":

- A generated, checked-in inventory file - `tests/goldens/form-document-settings.txt` - with one row per (node type, setting), tab separated.
- One case, in a new `FormDocumentSettingsInventoryTest` in `tests/UI.Tests`, that generates the set by reflection and compares the file with it character for character, reporting rows gained and rows lost rather than the first differing character.
- An update mode behind an environment variable, which rewrites the file and **always fails**, so that an update run cannot be mistaken for a passing one and the diff gets read before it is committed. `RegisteredClassInventoryTest` does this with `DATAPHOR_UPDATE_REGISTERED_CLASSES`; use the same pattern and the same kind of name.
- A header comment in the file saying what it is, that it is generated, and what rewrites it - again as the existing golden does.

Measured 2026-12-13, with a scratch program over `artifacts/layout/debug/bin` replicating the save mechanism's publish rule: **70 node types, 1,033 published members** (961 written as attributes, 69 lists - every one of them a node's `children` - and 3 written inline), across 208 distinct setting names. That is the size of the file to expect, give or take the inline expansion below; measure the final figure and put it in the fixture's remarks with the date rather than trusting this one.

### Where the file goes

`tests/goldens/` - **not** `tests/goldens/frontend/`. `FrontendDerivationGoldenTest` enumerates every file under `tests/goldens/frontend` recursively and compares that set with the derived forms it generates, so a file of ours in there fails that pass. Beside `registered-classes.txt` at the top level is the right place.

### The row shape

Node type, setting name as a document spells it, how it is written, and the member's type. Leave the shape open at the end for a further column: `debt-node-defaults-are-unchecked` asks a second question of this same walk - whether a member's declared default agrees with the value a fresh element really has - and the natural home for its answer is a column here rather than a second file. Say so in the fixture's remarks so that whoever takes that ticket finds the invitation.

Three details decide whether the file says what a document actually contains:

- **The name member is `bop:name`, not `name`.** The save mechanism writes whichever member the class declares as its name into the BOP namespace. Record it as a document spells it.
- **An inline member expands.** Three members are written inline rather than as a single attribute - `frame.sourcelink`, `notebookframepage.sourcelink` and `showformaction.sourcelink` - which means BOP writes each of *their* published members as a qualified attribute (`sourcelink.source="…"`). Expand them, or the file will claim three settings where a document carries several times that, and the one part of the format most likely to be got wrong by hand will be the part the file is silent about.
- **A list member is a child element, not an attribute.** The 69 `children` members are how a node's child elements are written. Record them as what they are; a reader of the file has to be able to tell "this element accepts these attributes" from "this element accepts child elements".

### Ask the product for the rule, do not restate it

The rule that decides what is published is `Serializer.GetPublishMethod` (`src/engine/Base/BOP/Serializer.cs`), and it is not obvious - it checks an explicit attribute, then value-ness, then read-only-ness and indexers, then `IList`, then delegates, then writability, in that order, and it consults the constructor-argument members that `BuildConstructorParamSources` finds. Reimplementing that in the test gives two spellings of one rule, and a drift between them is **invisible**: the file would claim a setting the save does not write, or miss one it does, and nothing else in the suite compares the two.

So promote the two methods instead. Both are private instance methods that use no instance state, so each becomes a `public static` with the existing instance code calling it - a move, not a rewrite, and additive to a public class's surface rather than a change to it. The test then asks the serializer what it publishes instead of guessing.

That makes `Alphora.Dataphor.BOP.Serializer` grow two public members, which a custom C# extension can see, so it needs a migration-note entry in the same commit: pick the page from the list in `docs/migration-notes.md` that owns C# extensions against this assembly, give the entry a `Look for` cell naming the literal `GetPublishMethod` (or the `nothing literal` form if that reads wrong for an addition), and run `python tools/docs-migration-notes/check_notes.py`.

## What this check does and does not do

Be explicit about this in the fixture's own remarks, because a reader who over-trusts it is worse off than one who does not have it:

- It **cannot** tell a real setting from state an element only has while it is running. It would not have reported any of the four defects above as defects.
- What it does is put a change to the format in front of a reviewer. That is its whole value, and it is the same value `registered-classes.txt` has.
- `debt-a-form-activation-round-trip-harness` and `debt-a-saved-form-is-not-checked-against-the-form-it-read` are the pass that catches run-time state reaching a document. This one is cheap and total; that one is expensive and sharp. Neither replaces the other and the remarks should say so, with the slugs.

## Edge cases & interactions

- **A pass that compares nothing with nothing.** A reflection sweep that silently found no node type, or resolved no member for one, would compare an empty generated set with a stale file and report a pass. Assert the sweep found every entry of the shipped table and at least one setting for each - `RegisteredClassInventoryTest` guards itself the same way, and its reasoning is written down at the site.
- **The update mode as an escape hatch.** The failure message must say to read the diff, not just to rerun with the variable set. A fixture whose failure reads "run with X=1" invites the next agent to regenerate a file rather than look at why it changed, which would turn this pass into decoration.
- **Ordering.** The file is a sorted list, so the sort must be ordinal and stable across machines, or a rewrite on another machine is a diff of the whole file. Order by node type then by setting name, both ordinal.
- **Members only a derived class has.** Several node types resolve to classes sharing a base; the sweep reads public instance members of the resolved class, so an inherited member appears under every node type that inherits it. That is right - it is a setting of each of those elements - and it is most of the 1,033. Say so in the header comment, or the file reads as repetitive noise.
- **Entries that are not nodes.** `session` resolves to a class that is no node at all; `NodeTypeRegistrationTest` records that and this sweep must agree rather than discovering it again. Treat the recorded exceptions there as the one place that fact lives, and cite it.
- **Interaction with the node-type walk.** Four passes now read the shipped table through `NodeTypes.Load()` - the registration pass, the checklist pass, the activation pass and this one. Keep the reading in `NodeTypes` and do not grow a second spelling of it.
- **Interaction with the reference documentation.** `feat-frontend-node-reference` in the backlog wants a generated reference page per node type, which is this same set with prose attached. Nothing to do here, but mention the file in that ticket's eventual implementation rather than generating the set twice - a line in the fixture's remarks pointing at the slug is enough.
- **Where the fixture lives.** `tests/UI.Tests`, because that is where the Frontend client assemblies are referenced. It constructs nothing and creates no control, so it needs no single-threaded apartment and no server - it should run in a second or two. Say that in the remarks, because every other fixture in that project needs one or both.

## Verification, and what not to test

The case is itself the check and the file is itself the assertion. Verified other ways: that the sweep is alive (the found-everything guards above), and that the promoted methods changed no behaviour (the existing passes over BOP - `FormDocumentRoundTripTest`, `FormCustomizationSaveTest`, `FrontendClientSerializationTest` and the `.d4l` and configuration readers' passes - all serialize through the same code and must be unchanged).

No test for the promotion itself: a method moved from private to public static with the caller delegating to it is what the compiler checks.

## TODO

- Read `tests/DAE.Server.Tests/RegisteredClassInventoryTest.cs` end to end first. It is the pattern this ticket follows - the row type, the inventory type with its own problem list and counts, the render, the update variable, the always-failing update run, the gained-and-lost diff - and copying its shape is cheaper and better than inventing a second one.
- Promote `Serializer.BuildConstructorParamSources` and `Serializer.GetPublishMethod` to `public static`, with the existing instance code calling them and no behaviour change.
- Add the migration-note entry for those two members and run `python tools/docs-migration-notes/check_notes.py`.
- Add the fixture in `tests/UI.Tests`: sweep the shipped node-type table through `NodeTypes.Load()`, resolve each entry's class, and collect every published member through the promoted rule, expanding inline members and recording the name member as `bop:name`.
- Add the found-everything guards: every table entry swept, at least one setting per node type, no duplicate rows.
- Generate `tests/goldens/form-document-settings.txt` with the update variable, read the whole diff, and commit it with the counts recorded in the fixture's remarks and the date.
- Write the fixture's remarks: what the file is, what this check cannot tell, the two slugs of the activation pass, and the invitation to `debt-node-defaults-are-unchecked` to add its column.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set and name the filter in the handoff: `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentSettingsInventoryTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FrontendClientSerializationTest"`, and because the promotion touches BOP, also `dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~RegisteredClassInventoryTest"`.
