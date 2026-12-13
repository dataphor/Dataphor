description: A multi-line text editing box on a form asked for no width at all, so beside other elements it was drawn as a sliver three characters wide. It now asks for a width in characters, defaulting to 40, and a form author can set that width the way they already set its height in rows.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/TextEditor/TextEditor.cs, src/windows/Frontend.Client.Windows/BaseElement.cs, src/client/Frontend.Client/ElementInterfaces.cs, tests/UI.Tests/TextEditorWidthTest.cs, tests/UI.Tests/ElementActivation.cs, tests/UI.Tests/AlignedElementWidthTest.cs, tests/UI.Tests/NodeTypeRegistrationTest.cs, docs/migration-notes/forms-and-the-windows-client/element-sizes.md, docs/migration-notes/extensions-user-interface.md, docs/architecture/frontend/layout.md, docs/contributing/node-type-checklist.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# A `texteditor` asks for a width in characters, with a readable default

## What landed

The `texteditor` element overrode the three height members and none of the three width ones, so it inherited `TitledElement`'s natural width of zero and a minimum of one average character - less than the width of the scroll bar the control keeps inside its own client area. A container shares its space out in proportion to what each child asks for, so an editor laid out beside anything else was drawn as a sliver: measured in the running client, 65 dots of a 430-dot row, three characters of a value that needed 343.

It now has a `Width` in characters beside the `Height` in rows, defaulting to 40 - `StaticText`'s default, a block of static text being the nearest thing in this client to a block of editable text - published as a `width` attribute that a form document and a derived column's `Frontend.Width` tag can both set. Its natural width is that count of characters plus what the control spends on itself, its minimum is one character plus the same, and its maximum is left inherited (the screen's working area), so an editor that stretched to fill its container still does. `ITextEditor` gains the member, and its `Height` documentation is corrected while there: it claimed a default of 1 where the element has always started at 6. Implement commit: `ticket(implement): bug-text-editor-asks-for-no-width`.

The chrome is read off the control rather than computed the way `AlignedElement` computes it, because this control draws no border and keeps both its scroll bar and its bookmark margin *inside* its client area, where `Control.DisplayRectangle` cannot see them. `tests/UI.Tests/TextEditorWidthTest.cs` is the reproduction, and four documents record the change.

## Review findings

The implement diff was read before the handoff was read.

### Checked and sound

**The design's central claim, re-measured rather than taken on trust.** The whole reason this element needs a chrome formula of its own is that `AlignedElement`'s - `Control.Width - Control.DisplayRectangle.Width` - answers zero here. Measured directly on 2026-12-13 in a scratchpad console program over `artifacts/layout/debug/bin`, at 96 dots per inch: `BorderStyle` is `None`, `Width` and `DisplayRectangle.Width` are both 100, so that formula answers **0**; the text area's three left margins are `IconBarMargin` (visible, 18 dots), `GutterMargin` (hidden, 24) and `FoldMargin` (hidden, 17), so the visible sum is 18 and the chrome 35. Summing the visible margins rather than writing 18 down is therefore not decoration - two hidden margins worth 41 dots sit in that collection waiting for someone to turn one on. And the scroll bar term is a reservation rather than an allowance for something that might not be there: with no scroll bar visible at all, `TextArea.Width` is 83 of the control's 100, the text area being laid out inside the scroll bar's width whether it shows or not.

**The handoff's headline table, re-measured the same way.** Driving the element through its own published `Width` and its two protected width answers: at 40 characters the natural width is **370** and the editor draws its text in **335** dots, 41 characters of the control's own 8-dot advance; the minimum is **44**, and laid out at 44 dots the editor draws in 9, one character over; the maximum is **1,920**, the working area, unchanged. Every figure matches. The control's font is Courier New 10 point, so the element's character arithmetic and the control's `WideSpaceWidth` really are two engines measuring one monospaced font, which is what makes the fixture's two sides independent rather than circular.

**What a width of zero or less does, which nothing validates.** `ITextEditor.Width` is documented as "at least 1" and no setter enforces it - exactly as `AlignedElement.Width` and `Height` do not. Measured: `width="0"` and `width="-5"` both answer a natural width of 35, the chrome alone (`CharacterWidths.DotsFor` returns 0 at or below zero rather than something negative), against a minimum of 44 - so natural comes out below minimum. Benign, and not new: `Container.AllocateProportionally` clamps each child's share to `Max` and then to `Min` on every pass, so such an element simply lands on its minimum, and an `AlignedElement` at `width="0"` has always been the same shape (natural 4, minimum 13). Nothing to do.

**`GetControlChromeWidth` being private and deliberately not an override is right.** `TitledElement` declares no such member; the like-named one is on `AlignedElement`, a sibling branch this element does not derive from, and its formula is the one measured at zero above. A reader will assume otherwise, which is what earns the `NOTE:` at the site its length.

**The setter.** `Width`'s setter calls `UpdateLayout()` whether or not the node is active, like `Height`'s beside it, and `Element.UpdateLayout` guards its whole body on `Active` - so there is no path from a dormant node to a null control. ("active or not" in the handoff describes the call, not its effect.)

**The derived-form half of the fix is real.** `libraries/Frontend/Source/Structuring/StructureBuilder.cs:367` writes a column's `Width` tag onto the element's `Width` property with no test of what element type the column derived to, so the *Member (width) not found* the migration note describes was reachable from any derived form whose text-editor column carried `Frontend.Width` or `Frontend.TextEditor.Width`. No derivation change was needed, and none was made.

**Nothing else implements the interface, and nothing else declares the property.** `ITextEditor` has exactly one implementation in the tree, so the new interface member breaks nothing inside the product; the migration note states the cost for an implementation outside it. `libraries/Frontend/Documents/Windows.NodeTypes.dnt` names node types only, with no per-property declarations, so the new published property needs no entry there. And `DefaultWidth = 40` is `StaticText.DefaultWidth` as its comment says, a count of characters in both places - no repeat of the dots-versus-characters `DefaultWidth` collision that `bug-schedule-element-has-no-size`'s review renamed away.

**The round trip is undisturbed, which is the compatibility question.** `FormDocumentRoundTripTest`'s recorded-difference table for `ProbeControls.dfd` - the one document in the repository carrying a `texteditor` - needed no new line, which is the fixture saying that the new attribute is omitted at its default and that the document still reads back as it was. The non-default spelling (`width="50"`) goes through the same `[Publish]`/`[DefaultValue]` mechanism `height` already uses on this class, and was not re-measured here.

**The tests, read as code under review rather than as a floor.** Two cases, each the reproduction of one half of the fix - the sweep for the natural width, the single case for the floor - and neither restates the implementation or stands anything in for a module the repository owns: each compares what the element asked for against what the control itself reports it needs. Nothing was cut and nothing added; there is no contract at this layer left unverified. The `ElementActivation` extraction is the right move - a second fixture needed the helper, so it was lifted rather than copied - and it left no stale `using` behind: `AlignedElementWidthTest` still uses its `WinForms` alias in four other places.

**Source hygiene and the documents.** Every file touched keeps its line endings, tabs and byte-order-mark state; the two new test files carry the mark the rest of `tests/UI.Tests` carries, and `ElementInterfaces.cs` keeps its absence of one. The diff on `TextEditor.cs` removes no line at all, which is the cheapest way to see that no shipped statement moved. Word counts re-measured rather than quoted: `layout.md` 847 of 1,500, `element-sizes.md` 1,799 of 4,000, `extensions-user-interface.md` 3,518 of 4,000. The architecture paragraph is placed where it continues the one before it and makes the general point - a control's chrome has to be read from the control, the two terms here not even scaling alike - rather than restating the instance.

### Fixed in this pass

- **A stale remark in `tests/UI.Tests/NodeTypeRegistrationTest.cs`**, which the handoff noticed and left: it said no form document in this repository names `texteditor`. `ProbeControls.dfd` has named it since the control probe was written, and doubly so - `FormDocumentRoundTripTest` deserializes every form document in the repository, so it constructs this element too and would notice a lost constructor. The remark now says that, and says what is still unique to that fixture: the reason the class is non-public is written down there and nowhere else.

### Parked as a tripwire

- **`TitledElement.GetControlNaturalWidth` answers zero, which is a trap for the next subclass** (`src/windows/Frontend.Client.Windows/BaseElement.cs`). This is the second defect of one shape: `bug-schedule-element-has-no-size` was an element that overrode no size member at all, and this one an element that overrode only the three height members. After this change every subclass of `TitledElement` overrides the natural width - `AlignedElement` from its character count, `Image` from its picture, `File` and `TextEditor` from their own controls - so there is no instance left, which makes the concern conditional rather than work. A `NOTE:` at the member says what a fifth subclass would get wrong, and says to hold the set with a reflection case in `tests/UI.Tests` rather than make the member abstract, which would break a custom C# element deriving from `TitledElement`.
- **The implementer's own tripwire at the two height answers was checked and left where it is.** Its `Border3DSize` term allows for a border this control does not draw; measured here, `Border3DSize.Height` is 2, so it is four dots of slack per editor, and taking it out would move the height of every form carrying one for no gain. The `NOTE:` at the site already says exactly that.

### Filed as a ticket: none

The one class-level invariant behind the finding above - that no element under `TitledElement` may silently ask for no width - has no instance left to fix, and buying it would cost either a compatibility break on a public extension point or a guard over four classes that a frozen node-type table makes unlikely to grow. It is recorded at the site instead. Everything else found was minor and fixed here.

### Not covered, and staying that way

- **One display resolution.** The fixture runs where `WindowsFormsSetUp` pins the whole assembly, 96 dots per inch, so that a geometry assertion is a statement about the code rather than about the machine. The 192-dot figures in the documents are by-hand measurements. That bound belongs to every geometry fixture in `tests/UI.Tests` and is not this ticket's to move.
- **No form was opened in the running client.** The behaviour is read off the shipped width answers and the shipped `LayoutControl`, which is what a container actually consumes; the live 430-dot row the numbers are anchored to was measured in the fix stage. The node-type checklist row says in as many words what was and was not observed on screen.
- **The bookmark icon bar is allowed for, not questioned.** Whether a data-entry memo box should show one at all is a visual decision about a shipped control that Dataphoria's own editors share, and the chrome method sums the visible margins, so turning it off would keep answering the right number with no further change.

## Tests run

Build first: `dotnet build Dataphor.slnx` - 0 errors, and no warning names any file this ticket touches.

One ring wider than the implement stage's targeted set, run once as two commands:

```
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~TextEditorWidthTest|FullyQualifiedName~AlignedElementWidthTest|FullyQualifiedName~CharacterWidthTest|FullyQualifiedName~TextElementSizeTest|FullyQualifiedName~ScheduleElementSizeTest|FullyQualifiedName~ScalingBaselineTest|FullyQualifiedName~DisplayScaleTest|FullyQualifiedName~CalendarPopupGeometryTest"
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~FormDocumentRoundTripTest|FullyQualifiedName~FormDocumentNodeTreeTest|FullyQualifiedName~FormDesignerCopyNodeTest|FullyQualifiedName~FormCustomizationSaveTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~NodeTypeRegistrationTest|FullyQualifiedName~NodeTypeChecklistTest|FullyQualifiedName~ScriptCompilerTest|FullyQualifiedName~FrontendClientSerializationTest|FullyQualifiedName~ControlConstructionTest|FullyQualifiedName~WindowsFormConstructionTest|FullyQualifiedName~FrontendClientEditorAttributeTest|FullyQualifiedName~RunTimeClassAssemblyTest"
```

**164 passed, 0 failed, 24 s.** The first command is every geometry and element-size fixture in the area - a regression in a width answer or in the shared `ElementActivation` helper would show up there. The second is the ring a new published property reaches: the form-document save and load path, the node-type table and this element's non-public class, the client's own serializer, and the two fixtures that construct every control and every element. `FullyQualifiedName~` rather than `Name~`, which matches test method names and so would have selected nothing for most of these fixtures.

The part commands were not run: nothing here touches the build or test infrastructure, the package files, the coverage runner, or the lexer, parser or compiler. No pre-existing failures surfaced, and `tickets/.pre-existing-error.md` was not written.

Documentation gates re-run after the edits, all clean: `python tools/docs-migration-notes/check_notes.py` (335 entries on 31 pages, 0 errors), `python tools/docs-size-check/check_size.py` (59 files, 0 over the limit), `python tools/docs-link-check/check_links.py` (4,280 links, 0 errors) and `python tools/path-hygiene-check/check_paths.py` (0 findings).
