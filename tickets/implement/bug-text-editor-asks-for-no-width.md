description: A multi-line text editing box on a form asks for no width at all, so it is drawn as a sliver a few characters wide and the text in it cannot be read. Give it a width in characters, with a readable default, and let a form author choose that width the way they already choose its height in rows.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/TextEditor/TextEditor.cs, src/client/Frontend.Client/ElementInterfaces.cs, tests/UI.Tests/TextEditorWidthTest.cs, tests/UI.Tests/AlignedElementWidthTest.cs, docs/migration-notes/forms-and-the-windows-client/element-sizes.md, docs/migration-notes/extensions-user-interface.md, docs/architecture/frontend/layout.md, docs/contributing/node-type-checklist.md
difficulty: medium
repro: verified
----
# A `texteditor` asks for a width in characters, with a readable default

## What is wrong

Every element on a form reports the size it would like; a `row` or a `column` shares out what it has in proportion to those answers, clamped to each child's minimum and maximum. A `texteditor` answers **zero** for its width.

`TextEditor` (`src/windows/Frontend.Client.Windows/TextEditor/TextEditor.cs`, 130 lines) overrides the three height members - `GetControlNaturalHeight`, `GetControlMinHeight` and `GetControlMaxHeight`, all computed from its `height` attribute in rows of text - and none of the three width ones. So it inherits `TitledElement`'s, which answer 0 for the natural width and one average character for the minimum. The whole of a text editor's natural width is therefore whatever its *title label* needs, and a container can squeeze it below the width of its own scroll bar.

Measured on a dormant element driven through the shipped width members and the shipped `LayoutControl`, at 96 and at 192 dots per inch (how to redo it is at the bottom):

| | 96 dpi | 192 dpi |
|---|---|---|
| `GetControlNaturalWidth()` | 0 | 0 |
| `GetControlMinWidth()` | 9 | 17 |
| what the control spends on itself | 35 | 52 |
| laid out at the 65 dots the probe form hands it, the text is drawn in | 30 dots = **3 characters** | 13 dots = **0 characters** |

The same element in the running client was measured on 2026-12-09 and is what the fix ticket reported: in a `row` 430 dots wide beside a `file` and an `image` it is handed 65 dots and shows `Type` of a 343-dot value. The element is usable only when it is the only thing in its container or inside something that stretches it.

Pre-existing rather than a port regression: the measuring code is as it was, and nothing in the resolution work changed it.

## What the control spends on itself, and why the existing formula does not see it

`AlignedElement` - the base of `text`, `textbox`, `numerictextbox` and `datetimebox` - already owns this idea: `GetControlChromeWidth()` answers `Control.Width - Control.DisplayRectangle.Width`, and its three width answers add it to what the declared characters cost. **That formula answers 0 for this control**, measured: the editor's `BorderStyle` is `None` (nothing in the client sets it), and it puts both the vertical scroll bar and its left-hand icon-bar margin *inside* its client area, where `DisplayRectangle` cannot see them.

What is actually between the control's outer width and the rectangle its text is drawn in, measured at both resolutions:

| | 96 dpi | 192 dpi | scales with the display? |
|---|---|---|---|
| vertical scroll bar, always shown | 17 | 34 | yes (`SystemInformation.VerticalScrollBarWidth`) |
| icon-bar margin (bookmarks), always shown | 18 | 18 | **no** - a constant inside the control |
| border | 0 | 0 | none is drawn |
| total | **35** | **52** | |

So the chrome has to be read from the control rather than assumed, and the icon bar is the term nothing else in this client has met. `TextArea.LeftMargins` is an `IList<AbstractMargin>`, public, and each margin answers `Size.Width` and `IsVisible`; summing the visible ones gives 18 here (the gutter and fold margins are invisible - `ShowLineNumbers` and `EnableFolding` are off) and keeps answering the right number if either is ever turned on. The vertical ruler (`ShowVRuler`, at column 100) is drawn inside the text view and costs no width.

The closest precedent for the whole shape is `Tree.InternalNaturalSize` (`src/windows/Frontend.Client.Windows/Tree.cs:205`): `DotsFor(_width) + border + VerticalScrollBarWidth` across, `ItemHeight * _height + border + HorizontalScrollBarHeight` down. This element's existing height answer is already that shape; the width answer is the half that was never written.

## What to change

**One site: `TextEditor.cs`, plus the interface the element publishes and the documents that record it.**

A `Width` in characters, beside the `Height` in rows that is already there, answered through `CharacterWidths.DotsFor` exactly as every other character-counting element answers its own:

- `TextEditor.Width`, `[Publish(PublishMethod.Value)]`, `[DefaultValue(DefaultWidth)]`, `[Description(...)]`, with a `public const int DefaultWidth`, shaped exactly like the existing `Height` property (whose setter calls `UpdateLayout()` unconditionally and is safe on an inactive node - `AlignedElementWidthTest` relies on that).
- `ITextEditor.Width` in `src/client/Frontend.Client/ElementInterfaces.cs`, documented in the house style of the `Height` member beside it (`<doc/>`, `<value>`, `<remarks>`).
- `GetControlNaturalWidth()` → `CharacterWidths.DotsFor(_width) + chrome`.
- `GetControlMinWidth()` → `base.GetControlMinWidth() + chrome`, which is the shape `AlignedElement` uses: one average character plus what the control spends on itself.
- `GetControlMaxWidth()` → **leave inherited** (the screen's working area, which is also what `GetControlMaxHeight` answers). It is a ceiling rather than a width the element asked for, and leaving it is what keeps an editor stretching into a container that has room, exactly as it does today.
- A method that answers the chrome - the visible left margins plus `SystemInformation.VerticalScrollBarWidth`. Naming it `GetControlChromeWidth` makes it greppable with the one on `AlignedElement`, but say in its comment that it is **not** an override (`AlignedElement` is the other branch of `TitledElement`) and why the two formulas differ, or a reader will assume one is the other.

### The default is 40 characters

Settled, with the reasons, because the implement stage should not have to re-derive it:

- `StaticText.DefaultWidth` is **40** characters, and a block of static text is the nearest thing in this client to a block of editable text. `AlignedElement.DefaultWidth` is 10, which is a single-line data-entry box and far too narrow for a six-row editor; the Frontend library's own multi-line script field is tagged `Frontend.Width = "50"` with `Frontend.TextBox.Height = "7"` (`libraries/Frontend/Documents/UpgradeBrowse.BeforeAdd.d4`), so 40 sits inside the range this product's own documents use.
- The element's `DefaultHeight` is 6 rows, so the default editor becomes 40 by 6 - a memo box, which is what the element is for.
- What that costs, measured: a natural width of **370** dots at 96 dpi and **721** at 192, where today it is the title label's 51 and 101. Laid out at those widths the text is drawn in 335 and 669 dots, which holds 41 characters of the editor's fixed-pitch font at either resolution.

### What a form will do differently

Worth stating in the ticket because it is the whole of the compatibility cost:

- **Every form carrying a `texteditor` gets wider, and no editor gets narrower.** A container weights each child by its natural width, so raising this element's natural width can only raise its own share; and a form that sizes itself to its contents now asks for the editor's width where it asked for the title's.
- The minimum rises from 9 dots to 44 (96 dpi) / 69 (192 dpi) - one character plus the control's furniture - so a container short of room can still squeeze the editor, but no longer below its own scroll bar. Measured: at 44 dots the text is drawn in 9, which holds one character; at the old minimum of 9 the drawing rectangle is negative.
- The maximum does not move, so nothing that stretches today stops stretching.

### The new attribute is deliberate, and it is a form-document surface

**This ticket adds a `width` attribute to the `texteditor` element of the `.dfd`/`.dfdx` form-document format, and a `Width` member to the public `ITextEditor` interface.** Saying so explicitly is what the compatibility rule asks for. It is additive in both directions:

- A document that does not write `width` reads back byte-identical, because `BOP.Serializer.ShouldPersist` omits a property equal to its `[DefaultValue]` - which is also what `tests/UI.Tests/FormDocumentRoundTripTest.cs` already asserts over `ProbeControls.dfd`, the one document in the repository carrying a `texteditor`.
- **It fixes a second, quieter defect.** The derivation already produces this attribute: `StructureBuilder.CreateColumnElement` (`libraries/Frontend/Source/Structuring/StructureBuilder.cs:367`) copies a column's `Frontend.Width` tag onto the element's `Width` property for *whatever* element type the column derived to, and `DerivationUtility.ExtractProperties` does the same for a `Frontend.TextEditor.Width` tag. Today that attribute lands on an element with no such member: verified by calling what the deserializer calls - `ReflectionUtility.FindSimpleMember(typeof(TextEditor), "width")` throws *Member (width) not found for class ... TextEditor* - which `BOP.Deserializer`'s attribute loop catches into its error list and keeps as unread content. So a derived form whose text-editor column carries a width loads with an error in the list and no width; after this change the tag simply works, with no derivation change at all.
- A custom C# extension that implements `ITextEditor` from scratch (rather than deriving from the shipped class) would no longer compile. Nothing in this repository does - the shipped `TextEditor` is the only implementor - but it is an extension-visible change and needs its entry.

### Not this ticket

- **The icon bar.** 18 dots of bookmark margin in a data-entry memo box is arguably waste, but `IsIconBarVisible` is set in `TextEdit`'s constructor, which Dataphoria's D4 and script editors share and where bookmarks are used. Turning it off for the element is a visual change to a shipped element and a separate decision; this ticket allows for the margin rather than removing it.
- **A `maxwidth` in characters**, the way `AlignedElement` has one. The maximum stays the screen's working area.
- **The 4 dots of border the height answers allow for.** `GetControlNaturalHeight` and `GetControlMinHeight` add `Border3DSize.Height * 2` for a border this control does not draw (measured: `BorderStyle` is `None`, `Width - DisplayRectangle.Width` is 0). It is harmless slack and changing it would move the height of every form carrying the element, so leave both height answers alone - and do **not** mirror the term into the width answers. A one-line `NOTE:` at the height member saying so is worth the keystrokes, because the next reader will ask why the width does not mirror the height.
- `tests/UI.Tests/NodeTypeRegistrationTest.cs` carries a doc comment claiming "No form document in this repository names `texteditor`", which `ProbeControls.dfd` has since made untrue. Correct it only if the implement stage is in that file anyway; it changes no behaviour.

## The test

One new fixture, `tests/UI.Tests/TextEditorWidthTest.cs`, modelled on `AlignedElementWidthTest` - which is the same question one branch of `TitledElement` over, and whose remarks explain the discipline this one should keep. The reproduction, verified to work before this ticket was filed:

- Sweep every count a form document plausibly declares (that fixture uses 1 to 60). For each: construct the element, set `Width`, read the shipped `GetControlNaturalWidth()`, drive the shipped `LayoutControl` with a rectangle of exactly that width - the worst case, what an element gets when it is the widest thing in its container - and assert the rectangle the editor draws text in holds that many characters.
- **Measure the need with the control's own metric, not with `CharacterWidths`.** The editor draws in a fixed-pitch font and publishes its own advance: `TextArea.TextView.WideSpaceWidth` is 8 dots at 96 and 16 at 192, which is exactly the GDI width of one digit at each. `DotsFor(N)` is calibrated with GDI+ and is 5 dots longer at one character and 19 longer at sixty, so the two sides of each assertion stay independent - the same crossing of engines `AlignedElementWidthTest` makes deliberately.
- **Read the drawn rectangle as `TextView.DrawingPosition`,** which the control fills in when it lays its text area out - so force one paint first. `Control.DrawToBitmap` into a throwaway bitmap does it with no form, no window and nothing shown; without it the rectangle is empty. (`TextArea.Width` minus the visible margins is the same number and needs no paint, but it is the fix's own arithmetic read back rather than what the control decided.)
- Against the shipped code every count fails - the natural width is 0 - which is the reproduction.
- A second case for the minimum is worth its two lines and is the other half of the change: laid out at `GetControlMinWidth()`, the editor still draws at least one character. It fails today at 192 dots per inch, where the old minimum of 17 dots leaves the drawing rectangle *negative*.
- **The element class is internal** (`class TextEditor`, no modifier - `NodeTypeRegistrationTest` records that as a deliberate compatibility fact, so do not make it public, and `tests/UI.Tests` has no `InternalsVisibleTo`). Reach it the way `NodeTypeTable` does: `Activator.CreateInstance` on `typeof(DBTextEdit).Assembly.GetType("Alphora.Dataphor.Frontend.Client.Windows.TextEditor")`, cast to the public `ITextEditor` to set `Width` and `Height`, and reflect for the two protected members (`GetControlNaturalWidth`, `LayoutControl`) and the two activation fields. Verified working.
- Activation is the two fields `AlignedElementWidthTest.Activation` fills - `ControlElement._control` and `TitledElement._characterWidths` - and nothing else; `_rowHeight` can stay unset, being height-only. Either copy that four-line helper or lift it into a shared file (`tests/UI.Tests/ControlConstruction.cs` is the precedent for a shared non-fixture file); keep its loud failure when a field is renamed.

## Documentation

- `docs/migration-notes/forms-and-the-windows-client/element-sizes.md` (1,270 of its 4,000 words) - one entry in the *How big an element on a form is* table, beside the schedule entry, which is the same shape: an element that asked for no size at all. It must say that forms carrying the element get wider and by how much, what the default is, that the attribute is new and optional, and that a derived form whose column carries a `Frontend.Width` tag stops reporting an error. `Look for`: `texteditor`, `Frontend.TextEditor.Width`, `Frontend.Width`, `Frontend.ElementType`.
- `docs/migration-notes/extensions-user-interface.md` (3,385 of 4,000 - keep the entry short) - the new `ITextEditor.Width` member and what it means for a class implementing the interface directly.
- `docs/architecture/frontend/layout.md` (625 of its 1,500 words) - the page that owns who pays for the difference between a control's outer width and its drawn area. Add what this ticket establishes: that `Width - DisplayRectangle.Width` sees only chrome *outside* the client area, that a control which keeps its scroll bar and margins inside it has to be asked a different way, and that one of this control's two terms does not scale with the display.
- `docs/contributing/node-type-checklist.md` - the `texteditor` row says "works" and its known-defect table has no entry for this. Record the defect and its fix the way the `grid` row records `bug-grid-column-clips-its-last-character`.
- Run `python tools/docs-migration-notes/check_notes.py`, `python tools/docs-size-check/check_size.py` and `python tools/docs-link-check/check_links.py` after editing.

## How to measure it again

A throwaway `net10.0-windows` console project outside the repository, `<Reference>` with `<HintPath>` at the six `Alphora.Dataphor.*` assemblies in `artifacts/bin/Frontend.Client.Windows/debug/` plus `ICSharpCode.TextEditorEx.dll` from the NuGet cache, all copy-local. Construct a `DBTextEdit`, build the element by reflection as above, call the width members, call `LayoutControl` at a chosen width, `DrawToBitmap` to force the paint, then read `TextArea.Width`, each `LeftMargins` entry's `Size`/`IsVisible`, and `TextView.DrawingPosition`/`WideSpaceWidth`. `Application.SetHighDpiMode(HighDpiMode.SystemAware)` as the first statement gives the 192-dot-per-inch numbers out of the same build (this machine is at 200 % scaling). No host, no session, no server, no window - about five seconds a run.

## TODO

- Add `Width` (in characters) to `ITextEditor` with the house doc-comment style, and to `TextEditor` with `[Publish(PublishMethod.Value)]`, `[DefaultValue(DefaultWidth)]`, a `[Description]` and a `public const int DefaultWidth = 40`, shaped like the `Height` property beside it.
- Add the chrome method - visible `LeftMargins` widths plus `SystemInformation.VerticalScrollBarWidth` - with the comment saying it is not an override of `AlignedElement`'s like-named member and why the formulas differ.
- Override `GetControlNaturalWidth` as `DotsFor(_width) + chrome` and `GetControlMinWidth` as `base + chrome`; leave `GetControlMaxWidth` inherited.
- Correct the `ITextEditor.Height` doc comment while you are in it: it says *Default: 1* where `DefaultHeight` is 6, and calls the element a textbox.
- Add the `NOTE:` at `GetControlNaturalHeight`/`GetControlMinHeight` recording that their `Border3DSize` term allows for a border this control does not draw, that it is left as shipped, and that the width answers deliberately do not mirror it.
- Write `tests/UI.Tests/TextEditorWidthTest.cs`: the natural-width sweep and the minimum-width case, measured as above.
- Write the four documentation changes and run the three documentation checks.
- Build (`dotnet build Dataphor.slnx`) and run the targeted tests only, naming the filters in the handoff: the new fixture, plus `FormDocumentRoundTripTest` (the one document carrying a `texteditor`, and the guard that an untouched document round-trips), `NodeTypeRegistrationTest`, `ScriptCompilerTest` (its case about this element's internal class) and `AlignedElementWidthTest` with `CharacterWidthTest` (the arithmetic reused here). Leave the wider run to review.
