description: If the visual form designer opens a screen that contains something it does not recognise, it warns about it once and then quietly saves the screen without it. The unrecognised part is gone from the file for good, and nothing warns at the moment it is lost.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Dataphoria/FormDesigner/FormDesigner.cs, src/windows/Dataphoria/Designers/DesignService.cs, src/engine/Base/BOP/Deserializer.cs
difficulty: medium
repro: verified
severity: corruption
likelihood: unusual
tradeoffs: Carrying on past what cannot be loaded is deliberate and useful — it is how a form written against a newer library still opens — and the warning at load time is real; refusing or warning on save makes the designer harder to use for the ordinary case where the author knows exactly what is missing and means to save anyway.
----
# A save silently drops the content the load could not read

The loader is lenient by design. `Deserializer` **reports** rather than throws, and `FormDesigner.HostFromDocumentData` appends `deserializer.Errors` to the Errors/Warnings pane as warnings and carries on, so a form that names a class or a setting this installation does not have still opens. That part works.

What is missing is the other half. The node tree that results is **short of whatever could not be loaded**, and *Save* serializes that tree straight over the file. The content is gone, and the save says nothing.

## Measured, 2026-11-30 (`ui-dataphoria-form-designer`)

A copy of a sample form was hand-edited to add two things: an element naming a class that is not in the node type table, and an attribute no node has.

```xml
<notarealnode bop:name="MissingClass" />
<statictext bop:name="StrangeAttribute" text="Probe" notarealattribute="surprise" />
```

**On open** the Errors/Warnings pane said exactly the right things, as warnings, and the designer carried on:

- `(Application:100133) Class (notarealnode) not found.`
- `(Application:100101) Member (notarealattribute) not found for class (Alphora.Dataphor.Frontend.Client.Windows.StaticText).  Overloaded and indexed properties are not supported.`

**On save** — plain Ctrl+S, no edits — the file came back with the element gone and the attribute gone, and nothing was said at all:

```xml
<statictext bop:name="StrangeAttribute" text="Probe" />
```

## Why this matters more than it looks

The case that bites is not a hand-broken file. It is a form belonging to a library whose own assembly is not loaded in this session — a custom node class an application ships. The designer opens the form, warns once in a pane the user may not have open, and the next save deletes that application's elements out of its own form.

## The shape of a fix

Everything needed is already known at load: `deserializer.Errors` says precisely what was dropped. What is missing is that nothing remembers it past the warning. Options, in the order they get harder:

- the design service remembers that the tree it holds came from a lossy load, and the save path asks first — naming what will be lost;
- or the loss is prevented: unreadable elements and attributes are carried through the tree untouched and written back as they came in, which is a change to what the node tree is;
- or saving is refused outright on a lossy load, which is the smallest change and the most annoying.

The middle option is the only one that keeps the content, and it is much the largest.

## How to know it is fixed

Two documents, one with an unknown element and one with an unknown attribute, opened and saved with no edits. Today each loses its unknown part with no warning at save time; the test is whatever the chosen fix makes true instead — content preserved, or the user asked.
