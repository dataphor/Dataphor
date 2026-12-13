description: A multi-line text editing box on a form asks for no width at all, so it is drawn as a sliver a few characters wide with scroll bars on two sides, and the text in it cannot be read.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/TextEditor/TextEditor.cs, src/windows/Frontend.Client.Windows/BaseElement.cs, src/client/Frontend.Client/ElementInterfaces.cs, tests/libraries/TestFramework.Controls/Documents/ProbeControls.dfd
repro: verified
severity: cosmetic
likelihood: normal-use
tradeoffs: Giving the element a width changes the size of every form that carries one, and the natural way to let an author choose that width is a new attribute on the element, which is a form-document surface and so a compatibility question in its own right.
----
# A `texteditor` asks for no width, so it is laid out as a sliver

## What is wrong

Every element on a form reports the size it would like, and a container shares out what it has in proportion to those answers. A `texteditor` answers **zero** for its width.

The element is a `TitledElement`, whose `GetControlNaturalWidth()` returns 0 unless a descendant overrides it. The two other `TitledElement` descendants that are not `AlignedElement`s do override it - `File` and `Image` both answer a real width - and `AlignedElement` answers `CharacterWidths.DotsFor(_width)`, what the author's declared count of characters costs in the control's own font. `TextEditor` overrides the three height members (`GetControlNaturalHeight`, `GetControlMinHeight`, `GetControlMaxHeight`, all from its `height` attribute in rows of text) and none of the width ones. So the whole of a text editor's natural width is whatever its *title* needs, and its minimum width is one average character.

Measured 2026-12-09 on `ProbeControls`, offscreen, through the running client (the recipe is in the `bug-static-text-and-trigger-captions-are-cut` ticket, under "How to measure the running form again"), at 96 dots per inch:

- `NotesEditor`, a `texteditor` with `title="&Notes"` and `height="6"`, reports minimum {51, 65}, natural {51, 155} and maximum {1924, 1066}. The 51 is its title label (47 dots) plus its margins (4).
- Sharing a `row` 430 dots wide with a `file` and an `image`, it is handed **65 dots**, of which 17 go to the vertical scroll bar: a text area 48 dots wide, about four characters of the Courier New 10 point the editor draws in, for a value 343 dots long. On screen it reads "Type".
- At 192 dots per inch it asks for {101, 287} and is handed 127, for a line 669 dots long.

The element is usable only when it is the only thing in its container, or inside something that stretches it - which is why no sample shows it and why the probe form, which puts three elements in a row, is where it was seen.

Pre-existing rather than a port regression: the measuring code is as it was, and nothing in the resolution work changed it.

## Why this is its own ticket, and not an arm on `bug-an-elements-width-leaves-no-room-for-its-border`

That ticket is about a control that *has* a declared width being given exactly that much for its text and nothing for the frame drawn around it - the fix is in `AlignedElement`'s width members and in who owns a control's chrome. This element has no declared width at all and is not an `AlignedElement`; the fix is a width answer where there is none, in `TextEditor.cs`. Both are in the same area and whoever takes the second one should read the first, which is why they name each other, but neither change is the other's.

## What has to be decided

- **Where the number comes from.** The element's interface (`ITextEditor`) has `height` in rows and nothing in columns. The obvious shape is a `width` in characters beside it, defaulting to something usable, answered through `CharacterWidths.DotsFor` exactly as `AlignedElement` answers its own - and a new attribute on a shipped element is a form-document surface, so it needs a migration note and must read back unchanged from a document that does not set it. A default with no new attribute is the smaller change and leaves an author no way to ask for a wider editor than the default.
- **What a sensible default is.** `AlignedElement.DefaultWidth` is 10 characters, which is far too narrow for a multi-line editor; the element's own `DefaultHeight` is 6 rows. Whatever is chosen, every form carrying a `texteditor` changes size, and the migration note has to say so.
- **Whether the minimum and the maximum move with it.** The inherited minimum is one average character and the inherited maximum is the screen's working area; a natural width without a minimum below it means a short container cannot squeeze the editor at all.

## Use cases

- A form that puts a `texteditor` beside other elements in a `row` shows a text area wide enough to read the value in, without the author having to wrap it in a container that stretches it.
- An author who wants a wider or narrower editor than the default can say so in the document, in the same units the other elements use.
