description: Give Visual Studio Code colouring for Dataphor's query language, so a developer editing those files outside the Windows development environment sees keywords, strings and comments distinguished rather than one flat colour.
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: tools/editor-support/bbedit/BBEdit_LM_D4.plist, src/windows/Dataphoria/TextEditor/Modes/D4-Mode.xshd, src/engine/DAE/Language.D4/BNF.txt
difficulty: medium
tradeoffs: Nothing in the product needs it and nobody has asked for it; a developer who edits these files in Visual Studio Code can select another language's colouring and get most of the benefit, and publishing an extension to a marketplace is an ongoing commitment rather than a one-off change.
----
## What is missing

D4 is the language customer applications are written in. Its files are `.d4` scripts and `.d4l` library descriptors, and the only editor that knows anything about them is Dataphoria, the product's own Windows development environment. Open a `.d4` file in Visual Studio Code and it is undifferentiated text: no keyword colour, no string colour, no comment colour, no bracket matching.

That matters more than it used to. The repository holds over 700 `.d4` files, deployments ship their applications as libraries of them, and increasingly the person editing one is not sitting in front of Dataphoria.

## What it would be

A Visual Studio Code language extension contributing a TextMate grammar for D4, registered for the `.d4` extension (and, if it is cheap, for the XML inside `.d4l`). Colouring only — keywords, identifiers, string and binary constants, line and block comments, numeric and money constants, operators and brackets. No completion, no diagnostics, no connection to a server; that is a language server, which is a separate and much larger idea.

## Why it is cheaper than it sounds

The lexical rules already exist in this repository in **three** independent forms, so the grammar is a translation rather than a design:

- `src/windows/Dataphoria/TextEditor/Modes/D4-Mode.xshd` — the syntax-highlighting definition the development environment's script editor uses. It is already the full keyword set with the comment and string rules, in the editor control's XML format, and it is deployed beside `Dataphoria.exe` and checked against the source folder by a test.
- `tools/editor-support/bbedit/BBEdit_LM_D4.plist` — a language module for the BBEdit editor, which is the same information in another editor's format. Someone has already done this translation once, for a different editor.
- `src/engine/DAE/Language.D4/BNF.txt` — the grammar itself, which is what settles any question the other two leave open.

## Open questions a person would have to decide

- **Where it lives and how it is published.** A folder under `tools/editor-support/` keeps it with the BBEdit module and costs nothing; publishing it to the Visual Studio Code marketplace means an account, a publisher identity and a release process, which is a commitment the project may not want. Installing from a folder works and may be enough.
- **Whether the three existing definitions should be generated from one source** rather than maintained in parallel. Three copies of a keyword list is three places a new D4 keyword has to be added. That is a real question and it may be the more valuable half of this ticket; it is also a bigger change than adding a grammar.
- **Whether `.d4l` is worth including.** It is XML, which Visual Studio Code already colours; the only gain would be colouring the D4 inside a descriptor's settings, which is rarely edited by hand.

## What this is not

Not a language server. A D4 language server built on the real compiler — completion from the live catalog, errors as you type, go-to-definition — is a separate backlog idea (`feat-tool-d4-language-server`), it needs a running engine, and none of the work here is wasted if it is ever built: a TextMate grammar is what a language-server client still uses for colouring.
