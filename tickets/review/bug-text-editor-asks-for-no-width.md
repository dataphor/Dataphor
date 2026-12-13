description: A multi-line text editing box on a form asked for no width at all, so beside other elements it was drawn as a sliver three characters wide. It now asks for a width in characters, defaulting to 40, and a form author can set that width the way they already set its height in rows. Review the element's two new width answers, the way it reads the control's own furniture, the new test fixture, and the four documents.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/TextEditor/TextEditor.cs, src/client/Frontend.Client/ElementInterfaces.cs, tests/UI.Tests/TextEditorWidthTest.cs, tests/UI.Tests/ElementActivation.cs, tests/UI.Tests/AlignedElementWidthTest.cs, docs/migration-notes/forms-and-the-windows-client/element-sizes.md, docs/migration-notes/extensions-user-interface.md, docs/architecture/frontend/layout.md, docs/contributing/node-type-checklist.md, tools/docs-migration-notes/pages.tsv
repro: verified
----
# A `texteditor` asks for a width in characters, with a readable default

## What changed

**`src/windows/Frontend.Client.Windows/TextEditor/TextEditor.cs`** (130 lines, now 206) gained a width in characters and the two width answers that spend it:

- `public const int DefaultWidth = 40` and a `Width` property shaped like the `Height` in rows beside it - `[Publish(PublishMethod.Value)]`, `[DefaultValue(DefaultWidth)]`, a `[Description]`, and a setter that calls `UpdateLayout()` when the value changes, active or not. The two attributes that the `Height` beside it does not carry are deliberate: they are what `AlignedElement.Width` carries, and the file now imports `Alphora.Dataphor.BOP` for `Publish`.
- `GetControlChromeWidth()` - **private, and deliberately not an override**; a `NOTE:` on it says why, because a reader will otherwise assume it is `AlignedElement`'s like-named member. It sums the visible entries of `TextArea.LeftMargins` and adds `SystemInformation.VerticalScrollBarWidth`.
- `GetControlNaturalWidth()` = `CharacterWidths.DotsFor(_width) + chrome`; `GetControlMinWidth()` = `base + chrome`, which is one average character plus the chrome, the shape `AlignedElement` uses.
- `GetControlMaxWidth` is **left inherited** - the screen's working area - with a comment at the site saying so, so an editor that stretches into a container with room still does.
- A `NOTE:` at the two height answers recording that their `Border3DSize` term allows for a border this control does not draw, that it is left as shipped because taking it out would move the height of every form carrying the element, and that the width answers deliberately do not mirror it. **This is the ticket's one tripwire** and it is parked at the code site; nothing about it is work today.

**`src/client/Frontend.Client/ElementInterfaces.cs`** - `ITextEditor.Width` added above `Height`, documented in the house style (`<doc/>`, `<value>`, `<remarks>`), and the `Height` doc comment corrected while in it: it said *Default: 1* where `DefaultHeight` has always been 6, and called the element a textbox.

Both source files keep their line endings, tab indentation and absence of a byte-order mark; the `git diff` on `TextEditor.cs` is **purely additive** (no removed lines at all), which is the cheapest way to see that no shipped statement moved.

## Measured, and what a form will do differently

Measured on 2026-12-13 by driving a dormant element through the shipped width members and the shipped `LayoutControl` in a throwaway console project (the recipe is in the fix ticket and was followed unchanged), at 96 and at 192 dots per inch. Every figure the fix ticket predicted reproduced exactly:

| | 96 dpi before | 96 dpi after | 192 dpi before | 192 dpi after |
|---|---|---|---|---|
| `GetControlNaturalWidth()` at the default 40 characters | 0 | **370** | 0 | **721** |
| text drawn in, laid out at that width | - | 335 dots = 41 characters | - | 669 dots = 41 characters |
| `GetControlMinWidth()` | 9 | **44** | 17 | **69** |
| text drawn in, laid out at the minimum | negative | 9 dots = 1 character | negative | 17 dots = 1 character |
| `GetControlMaxWidth()` | 1920 | 1920 (unchanged) | 3840 | 3840 (unchanged) |
| chrome the control keeps inside its own client area | 35 (scroll bar 17 + icon bar 18) | | 52 (34 + 18) | |

So every form carrying a `texteditor` gets wider and no editor gets narrower; the floor rises from below the control's own scroll bar to one character plus its furniture; and the ceiling does not move.

**The new attribute behaves additively in the document, verified by running the client's own serializer over the element.** With `Width` left at its default the serialization is `<texteditor height="7" />` - the attribute is omitted, which is why an existing document reads back byte-identical - and with `Width` set to 50 it is `<texteditor height="7" width="50" />`, lower-case as every BOP-written document spells a member. No serializer errors either way.

**The second, quieter defect is fixed too, and verified by calling what the deserializer calls.** `ReflectionUtility.FindSimpleMember(typeof(TextEditor), "width")` threw *Member (width) not found* before and now answers `Int32 Width`. That is the member `StructureBuilder.CreateColumnElement` and `DerivationUtility.ExtractProperties` already write a derived column's `Frontend.Width` or `Frontend.TextEditor.Width` tag onto, whatever element type the column derived to - so a derived form with such a tag on a text-editor column used to load with an error in its list and no width, and now simply works, with no derivation change. (`maxwidth` is still not a member, which is correct: the ticket deliberately did not add one.)

## The test

**`tests/UI.Tests/TextEditorWidthTest.cs`**, one new fixture, 187 lines, two cases, 0.65 s.

| Case | What it verifies |
|---|---|
| `ATextEditorDrawsTheCharactersItWasSizedFor` | Every count from 1 to 60: the element is built, `Width` set through the published `ITextEditor`, the shipped `GetControlNaturalWidth()` read, the shipped `LayoutControl` driven at exactly that width (the worst case - what an element gets when it is the widest thing in its container), and the rectangle the editor draws text in holds that many characters |
| `ATextEditorSqueezedToItsMinimumStillDrawsACharacter` | Laid out at the dots `GetControlMinWidth()` answers, the editor still draws at least one character - the floor a short container squeezes it to |

**Both are real reproductions, measured.** With the two width overrides renamed out of the way and the solution rebuilt, the sweep fails at **every one of the sixty counts** - *a texteditor declared 1 characters wide is computed at 0 dots and draws its text in 0, where that many characters need 8* - and the minimum case fails with *laid out at the 9 dots it answers as its minimum draws its text in 0, where one character needs 8*. The element source was then restored from a byte copy taken before the patch, and the restored file is byte-identical to the one this ticket hands over.

Three things in the fixture are worth a reviewer's eye, each with a comment at its site:

- **The need is measured with the control's own metric**, `TextView.WideSpaceWidth` (8 dots at 96, 16 at 192 - exactly one digit at each), not with `CharacterWidths`. The two sides of each assertion are therefore independent: `DotsFor(n)` is 5 dots longer at one character and 19 longer at sixty, which is the slack the sweep reports. This is the same deliberate crossing of engines `AlignedElementWidthTest` makes.
- **The drawn area is `TextView.DrawingPosition`**, which the control fills in only as it paints - so each measurement forces one paint into a throwaway bitmap, with no form and no window shown. The paint is **skipped when the control has no area**, because `Control.DrawToBitmap` throws `ArgumentException` on an empty rectangle: without that guard the reproduction failed with *Parameter is not valid* instead of a number, which is a worse reproduction. A control that never painted reports an empty drawing rectangle, which is the right answer.
- **The element class is internal**, which `NodeTypeRegistrationTest` records as a deliberate compatibility fact, so it is reached by name through its assembly and its two width members by reflection, each lookup failing loudly with a sentence naming what was renamed.

**One refactor to review, in test code.** `AlignedElementWidthTest`'s nested `Activation` helper - the four lines that fill `ControlElement._control` and `TitledElement._characterWidths` by reflection - is **lifted into `tests/UI.Tests/ElementActivation.cs`** (50 lines, `internal static`, the shape `ControlConstruction.cs` set) rather than copied, since both fixtures now need it and between them they cover both branches of `TitledElement`. The ticket allowed either; the diff on `AlignedElementWidthTest.cs` is the four call sites, the removed nested class, one `<see cref>` in its remarks, and the now-unused `using System.Reflection`. All four of its cases still pass.

## Tests run

Build: `dotnet build Dataphor.slnx` - succeeded, 0 errors, no new warnings.

Targeted set, run once after the final build, as the project's implement rule asks:

```
dotnet test tests/UI.Tests --no-build --filter "Name~TextEditorWidth|Name~AlignedElementWidth|Name~CharacterWidth|Name~FormDocumentRoundTrip|Name~NodeTypeRegistration|Name~NodeTypeChecklist|Name~ScriptCompiler"
```

**76 passed, 0 failed, 9 s.** Why each: the new fixture; `AlignedElementWidthTest` (the refactor above, and the discipline this fixture copies) with `CharacterWidthTest` (the arithmetic reused here); `FormDocumentRoundTripTest`, which is the guard that `ProbeControls.dfd` - the one document in the repository carrying a `texteditor` - still round-trips byte-identical through the form designer's save path now that the element has a new published property; `NodeTypeRegistrationTest` and `ScriptCompilerTest` for the element's internal class; and `NodeTypeChecklistTest`, because this ticket edits the checklist page it guards.

No regression ring was run here - that is review's, per the project's stage rule. Nothing in this diff touches the build or test infrastructure, the lexer, the parser or the compiler, so the part commands are not called for. No pre-existing failures surfaced, and `tickets/.pre-existing-error.md` was not written.

Documentation gates, all clean after the edits: `python tools/docs-migration-notes/check_notes.py` (335 entries on 31 pages, 0 errors), `python tools/docs-size-check/check_size.py` (59 files, 0 over the limit), `python tools/docs-link-check/check_links.py` (4,280 links, 0 errors) and `python tools/path-hygiene-check/check_paths.py` (0 findings).

## Documentation

- **`docs/migration-notes/forms-and-the-windows-client/element-sizes.md`** (1,270 → 1,799 of 4,000 words) - one entry beside the schedule entry, the other element that asked for no size at all. It says what moves and by how much, that the default is 40 characters by 6 rows, that the `width` attribute is new and optional and that a document not writing it reads back byte-identical, and that a derived form whose column carries a `Frontend.Width` tag stops reporting an error. `Look for`: `texteditor`, `Frontend.TextEditor.Width`, `Frontend.Width`, `Frontend.ElementType` - all four appear in the entry's own row, checked with the cross-check in `tools/docs-migration-notes/README.md`. The page's opening sentence now names a text editor beside the scheduling calendar.
- **`docs/migration-notes/extensions-user-interface.md`** (3,385 → 3,518 of 4,000) - a short entry for the new `ITextEditor.Width` member and the corrected `Height` documentation. It deliberately does **not** advertise `TextEditor.DefaultWidth` as public surface: the constant is `public` but its class is internal, so no other assembly can reach it. `Look for`: `ITextEditor`.
- **`docs/architecture/frontend/layout.md`** (625 → 847 of 1,500) - a new paragraph, placed straight after *The count buys the control's outer width* which it continues: that `Width - DisplayRectangle.Width` sees only the chrome drawn **outside** the client area and so is not the general answer; that a control keeping its scroll bar and margins inside it has to be asked for its parts; and that the two terms here do not scale alike - the scroll bar follows the display, the bookmark margin is a constant inside the control - so a control's chrome has to be read from the control rather than assumed.
- **`docs/contributing/node-type-checklist.md`** - the `texteditor` row moves from `works` to `works, with notes` and records the defect and its fix in the sentence form the `grid` row uses, and the known-defect table gains a row naming the one site, the cause, the fix, the measured numbers and the reproduction.
- **`tools/docs-migration-notes/pages.tsv`** - the two new entries' lines, in their pages' blocks.

## Known gaps and judgement calls, for review

- **The automated test only exercises 96 dots per inch.** `WindowsFormsSetUp` pins the whole assembly to `HighDpiMode.DpiUnaware` on purpose, so that a geometry assertion is a statement about the code and not about the machine. The 192-dot-per-inch column of the table above is a by-hand measurement, not a test. That is the same bound every geometry fixture in `tests/UI.Tests` has; it is not a gap this ticket introduced and there is nothing to fix at this layer.
- **`tests/UI.Tests/NodeTypeRegistrationTest.cs` still carries the stale doc comment** the fix ticket noticed - *No form document in this repository names `texteditor`*, which `ProbeControls.dfd` has made untrue. The ticket said to correct it only if the implement stage was in that file anyway, and it was not. It changes no behaviour; correct it inline if review is in that file.
- **The 18-dot bookmark icon bar is allowed for, not removed.** Whether a data-entry memo box should show one at all is a visual decision about a shipped element (`IsIconBarVisible` is set in `TextEdit`'s constructor, which Dataphoria's D4 and script editors share and where bookmarks are used), and the fix ticket put it out of scope. The chrome method sums the *visible* margins rather than assuming 18, so turning the icon bar off - or the line-number gutter on - would keep answering the right number with no further change.
- **No `maxwidth` in characters**, the way `AlignedElement` has one: the maximum stays the screen's working area, as the ticket specified.
- **No form was opened in the running client** for this change. The behaviour is read off the shipped width members and the shipped `LayoutControl`, which is what the fixture pins and what a container consumes; the live 430-dot row the numbers are anchored to was measured by the fix ticket on 2026-12-09 and is quoted rather than re-measured. Opening the probe form to see the wider editor is a reasonable thing for review to do if it wants it, and is not needed to judge the diff.
