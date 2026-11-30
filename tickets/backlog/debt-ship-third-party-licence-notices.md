description: The product ships other people's code - a dozen open-source components - but nothing it installs tells the user that, or under which terms. Most of those licences require the notice to travel with the software.
architecture: docs/modernization-plan.md#ws9-installer-and-release
files: LICENSE, Setup/, docs/architecture/third-party-code.md
tradeoffs: Nothing is broken today and no user has asked, so a maintainer could reasonably hold this until there is an installer to put the file in - which is exactly where it belongs, so the honest alternative to doing it now is doing it inside the installer work rather than never.
----
# Ship the third-party licence notices with the product

`LICENSE` at the repository root is Dataphor's own modified-BSD licence, and it is the only licence text the tree carries. But a built Dataphor installs a dozen components this project did not write: the code editor control, the docking window library, the PostgreSQL driver, the SQLite engine with its native interop, the SQL Server client with its native network interface, Roslyn, Newtonsoft.Json, CoreWCF and the ASP.NET Core assemblies it brings, and - under `Utilities/` - a whole copy of the WiX toolset. `docs/architecture/third-party-code.md` lists what they are and which version each is, which is the right record for a developer reading the repository and is not a notice that reaches a user.

Most of those licences require their notice to accompany a binary distribution. The permissive ones (MIT, BSD, Ms-PL, Apache) say so in as many words - "the above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software". The code editor is **copyleft**: it is the SharpDevelop editor under LGPL-2.1-or-later, and LGPL asks for more than a notice - the user has to be told the library is in there, under which terms, and be able to replace it with their own build. As a dynamically linked, unmodified assembly in its own file that condition is met in substance, but only if the notice is there to tell them.

## Why this is worth a ticket rather than a shrug

Dataphor is given away under a permissive licence precisely so that someone can build a commercial product on it. The people most exposed by a missing notice are therefore the product's own users, not its authors: they redistribute what this project hands them, and a notice file is the cheapest possible way to let them do that correctly. It is also work that gets more expensive the later it is done - by the time somebody asks, the question is "what did version 4.0.0 ship", which means reconstructing a dependency closure after the fact instead of generating it while the build already knows.

## What "done" looks like

Roughly: a single `THIRD-PARTY-NOTICES` file installed beside `LICENSE`, listing each component the distribution contains with its version, its licence name, and its licence text or a verbatim-quotable pointer to it; plus a line in the product's About box or its documentation saying where that file is. Whether it is written by hand from the package list or generated from the restore graph is an open question for whoever picks this up - generated is more honest and stays current, hand-written is a day's work and never silently drifts.

Two details that will come up:

- **A package's licence is not always one licence.** The code editor package embeds an SQL syntax definition taken from MiniSqlQuery under Ms-PL, inside an LGPL package. A notice generated from package metadata alone would miss that.
- **The WiX copy under `Utilities/` is a build tool, not something the product installs**, so it does not belong in a notice that ships - and it goes away with `Setup/` when the installer work lands anyway.

Natural home: the installer work (WS9, `installer-msi`), whose own known defect K16 already records a missing licence file - that entry is about Dataphor's own licence in the MSI, and this is the other half of the same gap. Do not file this against the ClickOnce item; the client is a subset of the same closure.
