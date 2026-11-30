description: Let ordinary code editors offer real help while editing Dataphor's query language — errors as you type, completion from the actual database definitions, and jump-to-definition — by exposing the product's own compiler through the protocol editors already speak.
prereq: feat-tool-vscode-d4-syntax
architecture: docs/modernization-plan.md#ws10-utilities-and-developer-tooling
files: src/engine/DAE/Compiling/, src/engine/DAE/Language.D4/, src/windows/Dataphoria/
difficulty: hard
tradeoffs: This is a large piece of new work with no customer asking for it, it needs a running engine with the application's definitions loaded in order to say anything useful, and the product already has an environment that does all of this — Dataphoria — so the honest case for it is reach rather than capability.
----
## The idea

Dataphoria, the product's Windows development environment, already knows how to tell a developer that a D4 script will not compile, what operators are in scope, and what a name refers to — because it asks a running server, and the server has the real compiler and the real catalog. Nothing outside Dataphoria can ask those questions.

A **language server** is the standard way to fix that. It is a separate program that an editor talks to over a well-known protocol (the Language Server Protocol), answering questions about a file being edited: diagnostics, completion, hover, go-to-definition, document symbols. Every mainstream editor is already a client of it. One server would make Visual Studio Code, Vim, Emacs, the JetBrains editors and others all understand D4 to the same depth.

## What makes this plausible here, and what makes it hard

**Plausible:** the hard part of a language server is usually having a compiler that can report errors with positions and resolve names without producing output. This product has one. The D4 lexer and parser report line and position, the compiler produces a message list rather than throwing on the first error, and the catalog is queryable as data (the system tables) — so operators, types, tables and columns in scope are a query away.

**Hard:** D4 is not a language you can analyse from a file alone. What an identifier means depends on the **catalog of a particular server with a particular set of libraries registered**. So the language server either hosts an engine of its own, with the application's libraries loaded and up to date, or it connects to a server the developer names and asks it. Both are real designs with real costs, and choosing between them is the first thing this ticket would have to settle:

- **Hosted engine.** Self-contained, works offline, and its answers are about a catalog built from the files on disk — which is usually what a developer editing those files wants. It means starting and keeping an engine inside the editor's tooling, and keeping it in step with edits.
- **Connect to a server.** Cheap to build, and its answers are about the server the application actually runs against, which is sometimes exactly right and sometimes misleading. It means the editor is useless without a server, and it means a developer's editor is issuing compiles against a shared instance.

## What a first version would answer

In the order they pay off:

- **Diagnostics** — parse and compile errors with their positions, as the developer types. This alone is most of the value, and it is the part the existing compiler messages give almost directly.
- **Completion** — operator names and signatures, table and view names, column names in scope, library names.
- **Hover** — an object's D4 declaration. The engine already emits exactly that: `System.Script(<name>)` returns a catalog object's declaration, and the reference documentation is built from it.
- **Go-to-definition** — for an object defined in a document in the workspace.

## Where it should not be built

Not inside Dataphoria. Dataphoria is a Windows Forms program; a language server is a console program that speaks a protocol over its standard streams. If this is ever built, the shared part is the engine and the compiler, and the natural home for the server is a program beside the command-line tool, reusing the same connection options.

## Why it is in the backlog

The plan lists it as an idea rather than a commitment. It is the largest of WS10's further ideas by a wide margin, nothing in the product depends on it, and the developers who most need it are the ones who already have Dataphoria. Its value is reach: it is what would let somebody maintain a D4 application without a Windows desktop at all.
