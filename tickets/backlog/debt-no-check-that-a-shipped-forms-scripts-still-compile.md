description: Some screens in the product carry small snippets of C# that run when a button is pressed. Nothing checks that those snippets still compile, so a rename anywhere in the client can break one and nobody finds out until a user presses the button.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/UI.Tests/ScriptCompilerTest.cs, tests/UI.Tests/FormDocumentNodeTreeTest.cs, src/client/Frontend.Client/ScriptAction.cs, libraries/Frontend/Documents/DocumentExpressionEditor.dfd
tradeoffs: Composing a script's source needs a host, which means a server and a session for what is otherwise a cheap document walk, and most of the 85 snippets only touch their own form's data - so a maintainer may judge the cost of the fixture higher than the handful of snippets that reach into a node's own class.
----
# Nothing checks that a shipped form's scripts still compile

A form document can carry a `scriptaction` or a `conditionalaction`: a snippet of C# or Visual Basic that the client compiles when the form is loaded and runs when the action fires. Measured 2026-12-08, there are **85 of them across 32 documents** under `libraries`, `samples` and `tests/libraries`.

Before it compiles a snippet, the client writes a field declaration for every named element on the form, so that the snippet can refer to those elements by name (`ScriptAction.BuildNodeReference`). The declared type is **the element's own class**, not the interface the rest of the client talks to it through. So a snippet can reach a member that exists only on the concrete class - and, by the same token, a snippet breaks the moment such a member is renamed or removed.

**Nothing in the repository compiles any of those 85 snippets.** `ScriptCompilerTest` compiles one sample's script and several literals written for the fixture, which covers the compiler and the preprocessor but not a single shipped document. `FormDocumentNodeTreeTest` builds the node tree of all 54 documents and all 26 customizations, and asks whether every element has a class and every attribute a property - but it never looks inside a script. `FormDocumentCorpusTest` asks only whether each document parses as XML.

## The instance that showed it

`bug-form-designer-save-writes-the-forms-runtime-state` renamed what `Notebook.ActivePage` means and put the page-that-is-showing on a new member, `SelectedPage`. One shipped document reads that value from a script: `libraries/Frontend/Documents/DocumentExpressionEditor.dfd`, whose `ValidateRequireds` snippet switches on the name of the page the user is on. The snippet had to be changed in the same commit, and the change was **reasoned rather than measured** - there was no way to run it. That document is the one behind the development environment's *document expression* dialog, so had the reasoning been wrong, every use of that dialog would have failed with a compile error from a snippet, and no test in the suite would have said a word.

## What correct looks like

**Every script a shipped form document carries compiles against the client that ships with it.** One case per document that has a script, or one case over the corpus with a per-document report - whichever reads better - failing with the compiler's own diagnostics and the document's name when one does not.

The snippet's source has to be composed the way the client composes it, so that the field declarations are part of what is compiled; compiling the snippet text alone would miss exactly the class of break described above.

## The obstacle to solve

`ScriptAction.ComposeSource` walks `HostNode`'s children for the names to declare, and `Node.HostNode` finds the host by walking the owner chain - so a document's tree has to be owned by a host before its scripts can be composed. `FormDocumentNodeTreeTest` deliberately has no host and no server, and its remarks ask that it stay that way. Either the fixture pays for a server and a session the way `FormSaveRuntimeStateTest` does for its last three cases, or composing the declarations is given a seam that takes the root node rather than the host. The forms are **not** activated either way: composing needs the tree, not a running form, which is what keeps this short of the cost of starting each form against its own application's tables.

## A second instance, and the obstacle looks smaller than it reads

`bug-schedule-element-has-no-size` reworked the two snippets in `tests/libraries/TestFramework.Controls/Documents/ProbeSchedule.dfd` to assign a `statictext`'s `Text` instead of the form's caption, and could not run them: its handoff had to say the two assignments were only statically sound. That is the same shape as the instance above - a snippet reaching a member of an element's own class, changed by reasoning because nothing in the suite compiles it.

Its review pass compiled both of them by hand, which is worth recording because it suggests the fixture need not pay for a server. The field declarations were built from the document's **XML** rather than from a node tree: every `bop:name`'d element's local name resolved to a class through the node-type table, each class put through `ScriptAction.ScriptVisibleType`, and the resulting declarations handed to `ScriptAction.ComposeSource` and `ScriptCompiler.Compile` exactly as the test fixture's existing `AScriptCompilesOnAFormCarryingANodeWhoseClassIsNotPublic` case does. Both snippets compiled. That route needs no host, no session and no server - only the document text and the node-type table `FormDocumentNodeTreeTest` already loads - so the choice in *The obstacle to solve* above may not be a choice: the declarations can be composed from the document. What it does **not** cover, and a node-tree walk would, is a name that only the tree knows, such as an element a customization adds or renames.
