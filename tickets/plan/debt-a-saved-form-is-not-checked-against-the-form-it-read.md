description: Nothing checks that opening a screen in the visual designer and saving it with no edits gives back the screen that was opened. Four settings have already been found being written into screens by the act of looking at them, each one by hand; a mechanical check would find the rest and keep finding them.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: tests/UI.Tests/FormDocumentRoundTripTest.cs, tests/UI.Tests/NodeTypeRegistrationTest.cs, tests/UI.Tests/NodeTypes.cs, src/engine/Base/BOP/Serializer.cs
tradeoffs: The check that actually catches the class has to start a server and activate a form per node type, which is the most expensive kind of test this suite has, and its findings are a queue of judgement calls rather than fixes - so a maintainer may prefer to leave the two known defects fixed and wait for the next instance to be reported.
----
## What is not checked

A form document is a list of elements and their settings. The visual designer opens one by building the elements, **starting** them - connecting data, creating controls, showing the form - and then showing them in a pane; *Save* writes those same started elements back out. So any setting an element changes about itself once it is running is written to the file as though the author had chosen it.

`FormDocumentRoundTripTest` puts all 54 form documents in the repository through the designer's save path and compares the result with the original, which is what guards the format. It deliberately never starts a form - it needs no server and no window that way - and starting one is exactly the step that introduces this kind of difference. So the class is invisible to it.

Four instances were found by hand, each by someone noticing something odd in a saved file:

- a data source whose data could not be loaded was written back switched off, permanently
- a source added in the designer was written back switched off before it was ever used
- the form's list of load errors was written out as screen content, in a shape nothing can read back
- a tabbed element was written back opening on a particular tab, in all 15 cases in this repository the first one, whether or not the author ever said so

`bug-a-form-save-writes-state-no-document-can-hold` and `bug-form-designer-save-writes-the-forms-runtime-state` fix those four. Nothing stops the fifth.

## The check that catches the class

**A form that is opened and saved with no edits is the form that was read** - the same invariant `FormDocumentRoundTripTest` asserts, with the form actually started in between. One case per element type, over a document the fixture writes rather than over the shipped corpus, because a shipped form needs its application's own tables and libraries to start at all:

- one hosted server and one client session for the whole fixture, the way `AttachedDataViewTest` and `WindowsClientSmokeTest` each stand one up;
- for each element type in the shipped node-type table (`libraries/Frontend/Documents/Windows.NodeTypes.dnt`), a minimal document holding a form with that element in it, with whatever a valid parent and a valid child require;
- deserialize it, serialize it, keep the result; then deserialize it again, **start** the form, serialize that, and compare the two.

Any difference is a setting the element gave itself by running, and the case names the element, the setting and both values. The four instances above are all differences this would have reported. Three things to settle while writing it, none of them obstacles: an element type that cannot be started without data at all is recorded as such rather than skipped silently; the host's root has to be a `FormInterface`, because the Windows session reports errors through a modal dialog when it cannot find one and nothing in a test run closes that; and a started form must be closed on every path, for the same reason.

`NodeTypeRegistrationTest` already constructs every element in the table with no server and no host, so the walk over the table exists; this is a second, more expensive question asked of each entry. `debt-node-defaults-are-unchecked` is a third question over the same walk - whether an element's claimed default agrees with the value it really starts with - and whoever takes both should expect to write one walk and ask both questions from it.

## The cheaper check, if that one is judged too expensive

A checked-in list of every setting the save mechanism would write for every element type, asserted both ways, the way this project already holds the node-type checklist and the control resource names. It is pure reflection - no server, no window, a second or two - and today it would be 1,033 entries across the table.

It is weaker, and it is worth being clear about how: it cannot tell a real setting from run-time state, so it would not have reported any of the four instances on its own. What it does is make a new published setting show up in a diff, where a reviewer has to look at it and ask the question. That is worth something on its own account, because the set of settings each element accepts **is** the form document format, which this project has declared a compatibility surface and which nothing currently pins.

## What happens if we do nothing

The two tickets above fix the four known instances and the next one is found the same way: by a person opening a saved form and noticing. The cost is not that forms break loudly - three of the four were silent - but that the designer cannot be trusted to leave a form alone, which is the one thing a format guard is for.
