description: The desktop client draws sharply at whatever screen scaling the machine was signed in at, but goes soft if the user changes the scaling or drags the window to a second monitor set differently; make it redraw itself sharply instead.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/WindowsClient/Frontend.Client.Windows.Executable.csproj, src/windows/Frontend.Client.Windows/Element.cs, src/windows/Frontend.Client.Windows/BaseElement.cs, src/windows/Frontend.Client.Windows/Forms/BaseForm.cs, src/windows/DAE.Client.Controls/ControlColor.cs
tradeoffs: A multi-monitor setup with two different scalings is not how most people run, a stretched window is correctly sized and perfectly usable rather than broken, and the work means invalidating every cached font measurement in the layout engine and finding a per-display replacement for the system-wide metrics the layout code reads — a maintainer may well decide a slightly soft window on the second monitor is a fair price.
----
# Redraw the client sharply when the display's scaling changes

## What this is

Windows offers an application three answers to "do you understand the screen's resolution": no, yes-for-the-whole-machine, and yes-for-each-monitor-moment-by-moment. The client gives the middle answer. `ui-client-dpi-mode` chose it on purpose and recorded why: it is one project property and one call, and it makes the client sharp on the display the machine was signed in at, which is the display almost everyone uses.

What the middle answer does not cover is a change *while the program is running* — the user changing the display scaling, or dragging a window onto a second monitor set to a different scaling. Windows then stretches the window: correctly sized, nothing clipped, but soft, exactly as the whole program looked before `ui-client-dpi-mode`.

## Why it was not done then, and what has to change for it

Three things stood in the way, and they are worth stating because two of them may clear on their own:

- **The layout code reads machine-wide measurements.** `SystemInformation`'s scroll-bar heights, border sizes and icon sizes are one value for the whole machine, so on a monitor at a different scaling they are simply the wrong number. Each use needs a per-display source.
- **Font measurements are cached once.** `_averageCharPixelWidth`, `_rowHeight` and `_labelPixelSize` are each computed when an element becomes active and kept. Every one of them would have to be thrown away and recomputed when the display changes, and the layout re-run from the form down. The layout engine is a good shape for this — it recomputes everything from live font metrics on every pass — so this part is plumbing rather than redesign.
- **The resolution conversion added by `feat-windows-client-dpi-awareness` is resolved once per process.** That is correct for a machine-wide answer and wrong for a per-monitor one. The `NOTE:` at that seam names its replacement: a scale taken from the form the element belongs to, reached through the root-form interface the layout engine already walks to.

**The condition this item used to wait for has cleared** (2026-11-30, `37.5-ui-editor-and-docking`): the checked-in text editor binary is now the maintained `ICSharpCode.TextEditorEx` package. But it is a build of the *same* control, with the same custom painting and no source change in this tree, so clearing it removes the risk of doing the work twice without answering anything: nobody has yet measured what that control does when the display's resolution changes underneath it, and that measurement is still part of this item.

The development environment's own high-resolution ticket, `ui-dataphoria-dpi-awareness`, was asked to measure the replacement components under a resolution change and to decide whether per-monitor awareness is reachable for *that* program. Its answer is most of the answer for this one, so read it before picking this up. The two programs do not have to agree — the mode is per process.

## What the development environment's planning found about the two replaced components (2026-11-30)

Planning `ui-dataphoria-dpi-mode` examined both of them. This is **inspection of the two assemblies, not a measured resolution change** — changing the display scaling and signing Windows out and back in is a by-hand step nobody has taken — but it is decisive enough that this item should not expect the replacements to have cleared anything.

**The docking library has no reaction to a resolution change at all.** `DockPanelSuite` 3.1.1 was decompiled and searched: across its 110 sources, `dpi` appears on exactly four lines. Two are `PatchController.EnableHighDpi` (which defaults to true and only makes a pane caption button stretch its bitmap into the button rather than draw it at its own 16 dots), and two are `PatchController.EnablePerScreenDpi` (which defaults to false and only bounds the drag indicator window to the screen under the mouse instead of the whole virtual desktop). There is no `WM_DPICHANGED` handling, no `OnDpiChanged` override and no re-measure hook. And the `VS2005` theme measures every tab and caption height from a `Font` the theme creates once and shares across every panel in the program, whose `Height` resolves against the system resolution rather than a window's — so on a second monitor at a different scaling every docked strip would be measured for the primary monitor. The client does not use this library, so this constrains the development environment rather than this item; it is recorded here because this item's text named the replacement as something that might have cleared the way.

**The text editor caches its font metrics and only reconsiders them when the `Font` object changes.** `ICSharpCode.TextEditorEx` 1.4.0 — which the client *does* load, for the `texteditor` element — is font-relative throughout (`FontHeight`, `SpaceWidth`, `WideSpaceWidth`), and its single resolution reference is `FontContainer.TwipsPerPixelY`, a `static` computed once per process from a memory bitmap's `DpiY`. `TextView.OptionsChanged` recomputes `fontHeight`, and the one call site that re-runs it compares the current `Font` against the last one, which a resolution change does not alter. So **the measurement this item was waiting for has an answer: the editor is correct in a system-aware process and stale in a per-monitor one, and giving it a re-measure hook means patching a third-party control this tree has no source for.** That does not sink the item — the editor is one element among dozens — but it means a per-monitor client has a known soft spot, and whoever picks this up should decide up front whether the `texteditor` element is in or out of scope.

Nothing here changes this item's own measurements or its decline argument.

## What would say it worked

A person watching the client on a two-monitor machine with the monitors at different scalings: dragging a form from one to the other and back leaves it the right size and sharp on both, with nothing clipped and no label cut off, and changing the display scaling while the client is running does the same. The same forms the earlier two tickets were checked against — the connection form, the error dialog, a browse and an edit form from each data-shaped sample, and `Sample.Components`' element forms.
