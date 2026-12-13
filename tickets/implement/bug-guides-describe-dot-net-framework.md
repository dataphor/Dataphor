description: The user guide, the developer guide and the glossary still tell the reader that the product runs on an old Microsoft runtime that this release does not use, so someone could install the wrong thing before trying to run it. Three other mentions of that runtime are correct history and stay.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/users-guide/architectural-overview.md, docs/users-guide/dataphor-server.md, docs/users-guide/deploying-the-windows-client.md, docs/developers-guide/d4-catalog.md, docs/developers-guide/dataphor-product-anatomy.md, docs/developers-guide/form-automation.md, docs/developers-guide/presentation-overview.md, docs/developers-guide/implementing-data-types.md, docs/glossary.md
difficulty: easy
repro: verified
----
# The guides still describe the .NET Framework

Release 3.x ran on the Microsoft .NET Framework. Release 4.0 runs on .NET 10, there is no .NET Framework build, and the only prerequisite is the .NET 10 SDK (root `AGENTS.md`). The converted guides were written for 3.x and still say otherwise.

## The measured inventory

The fix stage widened the sweep. The original ticket searched for the literal string `.NET Framework` and found 14 occurrences on 7 pages; three more sentences describe a *concept* the .NET Framework supplied - an **application domain**, which on .NET 10 is one per process with no API to make another - without naming the framework, so a search for the name alone misses them. One more is in the glossary, which the install image ships beside the guides and which the original search's path list did not cover. Measured 2026-12-13:

```bash
grep -rn "\.NET Framework" docs/users-guide/*.md docs/developers-guide/*.md docs/glossary.md   # 15
grep -rni "application domain" docs/users-guide/*.md docs/developers-guide/*.md                # 4, one of which is also in the 15
```

That is **16 distinct sentences on 10 pages**. Three of them are correct and stay, so **13 sites on 9 pages change**; `docs/users-guide/troubleshooting.md` needs no edit at all, despite being in the original ticket's file list.

## The three that are correct and stay

Do not touch these. Each is about release 3.x or about Windows, not about what this release runs on.

| Where | What it says | Why it is right |
|---|---|---|
| `docs/users-guide/deploying-the-windows-client.md`, line 86 | "ClickOnce itself is a Windows feature built on the .NET Framework, which is part of Windows, so there is no prerequisite to install for the deployment mechanism." | ClickOnce's install-and-update engine *is* the .NET Framework's, and that framework ships in Windows - which is exactly why the deployment mechanism needs no prerequisite. The maintainer's page says the same thing for the same reason (`installer/clickonce/README.md`, line 43: ClickOnce *is* a .NET Framework feature, so a machine that can install a deployment at all has the runtime it needs). |
| `docs/users-guide/deploying-the-windows-client.md`, line 110 | "nothing has tested a single ClickOnce update that replaces a .NET Framework payload with a self-contained .NET 10 one" | A statement about a 3.x payload, in the section on upgrading a 3.x deployment. |
| `docs/users-guide/troubleshooting.md`, line 82 | "This is the program's behaviour as this release ships, and it behaved the same way on .NET Framework." | A statement about 3.x behaviour, told deliberately so a reader who remembers 3.x does not read the behaviour as a regression. |

This follows the convention `docs-retire-removed-client-text` set for the same guides: running text describes 4.0, and the fact that 3.x was different survives where it is explicitly historical.

The one of the three worth a small edit is the ClickOnce sentence - not because it is wrong but because it is the sentence a future sweep is most likely to "correct" wrongly, three paragraphs below a table of .NET 10 runtime prerequisites. Half a sentence makes it unmistakable to the next reader of either kind, for example: "ClickOnce itself is a Windows feature built on the .NET Framework that ships as part of Windows - not on the .NET 10 runtime the client itself uses - so there is no prerequisite to install for the deployment mechanism."

## The thirteen sites to change

Line numbers measured 2026-12-13. Read each sentence in place: the recommended wording below is a recommendation, and the one thing not to do is a replace-all.

| Where | Current | Recommended |
|---|---|---|
| `docs/users-guide/architectural-overview.md`, line 29 (three sentences, one line) | "The Dataphor product is built using the Microsoft .NET Framework. The .NET Framework provides a component library, a set of compilers, and an execution runtime. The Dataphor platform can be altered and extended using capabilities of the .NET Framework such as dynamic class loading." | A name swap; all three claims hold of .NET 10, including the third. Something like: "The Dataphor product is built on Microsoft .NET, and release 4.0 runs on .NET 10. .NET provides a component library, a set of compilers, and an execution runtime. The Dataphor platform can be altered and extended using capabilities of .NET such as dynamic class loading." |
| `docs/users-guide/dataphor-server.md`, line 5 | "can be hosted within a Microsoft Windows Service, or directly within a .NET application domain" | The in-process-hosting point is still true; "application domain" is the part that has to go: "or directly inside another .NET application". |
| `docs/users-guide/dataphor-server.md`, line 78 | "The Dataphor Server can be hosted in a Microsoft Windows Service, or within a .NET application domain, typically within the Dataphoria IDE." | Name the hosts this release actually has: "...or inside another .NET application that starts it in its own process - the development environment, the Windows client and the `dataphor` command-line tool each can." |
| `docs/developers-guide/d4-catalog.md`, line 130 | "reference host language (.NET Framework) implemented code" | "host language (.NET) implemented code" |
| `docs/developers-guide/d4-catalog.md`, line 547 (table header cell) | "Native (.NET Framework)Type" | "Native (.NET) Type" - the missing space is a conversion artifact; fix it in the same edit. |
| `docs/developers-guide/dataphor-product-anatomy.md`, line 37 | "Collectively, these subsystems reside in a .NET Framework application domain hosted within an operating system process." | The application domain is not a layer worth naming on .NET 10 (see below): "Collectively, these subsystems reside within a single operating system process." |
| `docs/developers-guide/dataphor-product-anatomy.md`, line 39 | "can be hosted within any .NET Framework application, or within a Windows Service" | "within any .NET application, or within a Windows Service" |
| `docs/developers-guide/dataphor-product-anatomy.md`, line 51 | "The CLI is a set of .NET Framework interfaces" | "a set of .NET interfaces" |
| `docs/developers-guide/form-automation.md`, line 208 (table header) | "Native Representation (.NET Framework type)" | "Native Representation (.NET type)" |
| `docs/developers-guide/form-automation.md`, line 229 (table header) | the same header, over the plural-structuring table | the same change |
| `docs/developers-guide/presentation-overview.md`, line 29 | "Each entry in this component types table specifies a .NET Framework type to be used" | "specifies a .NET type to be used". This is also an internal consistency fix: the next paragraph already says "the Frontend.Client.Source .NET type". |
| `docs/developers-guide/implementing-data-types.md`, line 430 | "Any file marked to be registered as an assembly is then loaded into the Dataphor Server application domain, and searched for the DAERegisterAttribute." | "...is then loaded into the Dataphor Server's process, and searched for the DAERegisterAttribute." |
| `docs/glossary.md`, line 369 | "the native representation of values of type `System.Integer` is as a value of type `Int32` in the .NET Framework" | "...as a value of type `Int32` in .NET". The glossary has the same reader as the guides: the install image ships the three guides, the glossary and the bibliography together. |

## Two facts to get right

**Application domains.** On .NET 10 a process has exactly one and there is no way to create another - `AppDomain.CreateDomain` is on the removed-API list in `docs/migration-notes/extensions-platform.md` and in the plan's own list. The engine only ever reads `AppDomain.CurrentDomain` (`src/engine/Base/ReflectionUtility.cs`, `src/engine/Base.Windows/AssemblyUtility.cs`, `src/engine/Base.Windows/LibraryAssemblyResolver.cs`) and creates none, so the domain is a word with nothing behind it and the sentences lose it rather than rename it. Do **not** replace it with a claim about how many server instances one process can hold: this ticket did not establish that, and the sentences do not need it.

**Dynamic class loading is real, and is the mechanism those sentences point at.** `docs/architecture/libraries-and-class-loading.md` is the page that owns it: registering a library does `Assembly.LoadFrom` on each file marked `isassembly`, registers the assembly with the per-process `LibraryAssemblyResolver`, reads its `[DAERegister("...")]` attribute and calls that class's static `GetClasses()` for a D4 class name to type map, and everything D4 binds to C# goes through `ClassLoader.CreateObject`. So the architectural overview's "can be altered and extended ... such as dynamic class loading" stays, and `implementing-data-types.md`'s sentence keeps its meaning with "process" in place of "application domain". Read that page before rewording either, and do not add architecture text to the guides: that page owns the subject.

## Also on a page this ticket edits

`docs/users-guide/dataphor-server.md` line 88 begins "ecause the Dataphor Server is essentially..." - a dropped capital B inherited from the AsciiDoc conversion. `docs-retire-removed-client-text` recorded it in its known gaps and left it to the pass that owns the page; this is that pass, and it is one character. Fix it and list it in the handoff. The other defect recorded there, run-together headings in `docs/developers-guide/d4-comparison-with-sql.md`, is on a page this ticket does not touch: leave it.

## What is out of scope

- **Elsewhere under `docs/`**, where `.NET Framework` appears 40 times and is correct every time: `docs/modernization-plan.md` and `docs/modernization-plan/`, `docs/migrating-to-4.0.md`, `docs/migration-notes.md` and `docs/migration-notes/`, `docs/architecture/third-party-code*`, `docs/contributing/`. Those documents exist to compare 3.x with 4.0. `docs/reference/` has none.
- **Vocabulary that is still accurate** and which a next sweep should not chase: `docs/users-guide/dataphor-service.md` line 335 "a Microsoft .NET application", `docs/users-guide/dataphoria-libraries.md` line 39 "Microsoft .NET assemblies", and "a .NET CLR class" / "a .NET CLR type" in `docs/developers-guide/implementing-data-types.md` line 34 and `docs/developers-guide/scalar-type-mapping.md` line 23. .NET and the CLR are what this release runs on.
- **The wider "make the guides describe 4.0" sweep.** This ticket closes the runtime-name instance of the class `docs-retire-removed-client-text` recorded - "Other 3.x-isms in the guides are untouched and unsurveyed". It does not survey the rest, and should not grow to.

## No test, no migration note

**No test.** The reproduction is the grep above, recorded in this ticket. Prose under `docs/` is deliberately outside the one source scan that exists for this shape of defect: `RetiredDomainTest` in `tests/UI.Tests` says so in its own comment - prose is "content a reader judges rather than something the product opens, and what should replace it is a question of its own" - and a vocabulary guard over the guides would need an allow-list of the three historical sentences above, which is more machinery than the three sentences are worth. The project's testing rule asks a bug fix for its reproduction; a grep in the ticket is that, and there is no code change here to characterize.

**No migration note.** Nothing an application, a deployment script or a C# extension could notice changes: this is wording in the guides. Do not add an entry.

**Run both documentation checks**, as the comparable documentation ticket did, because the documentation workflow runs them. Baseline measured 2026-12-13, before any edit:

```
python tools/docs-link-check/check_links.py   # 566 files scanned, 4274 links checked, 0 errors, 0 pending, 18 external
python tools/docs-size-check/check_size.py    # 58 files checked, 0 over the limit, 0 excepted
```

Both should come back identical: no link is added or removed, and the size checker gates `docs/architecture/` and `docs/migration-notes/` only. No build and no `dotnet test` run: nothing under `src/`, `libraries/` or `tests/` changes. If the diff grows to include any of those, say so in the handoff and run the targeted tests for it.

**Source hygiene.** All ten pages are CRLF with no byte-order mark (measured 2026-12-13). Keep each file's line endings and byte-order-mark state, change only the sentences named, and do not reflow or re-wrap the paragraphs around them - each paragraph is one long line and must stay one line.

## TODO

- Read the architectural overview's paragraph at line 29 and `docs/architecture/libraries-and-class-loading.md`, then rewrite the three sentences so the runtime is named correctly and the dynamic-class-loading claim still describes the real mechanism.
- Fix the two hosting sentences in `docs/users-guide/dataphor-server.md` (lines 5 and 78), naming the hosts this release has rather than an application domain.
- Fix the dropped capital at the start of `docs/users-guide/dataphor-server.md` line 88.
- Add the clarifying clause to the ClickOnce sentence in `docs/users-guide/deploying-the-windows-client.md` line 86, and leave line 110 alone.
- Leave `docs/users-guide/troubleshooting.md` untouched; confirm in the handoff that it was read and why nothing changed.
- Fix the two sites in `docs/developers-guide/d4-catalog.md`, including the missing space in the table header at line 547.
- Fix the three sites in `docs/developers-guide/dataphor-product-anatomy.md`, dropping the application domain from line 37 rather than renaming it.
- Fix the two table headers in `docs/developers-guide/form-automation.md` (lines 208 and 229).
- Fix `docs/developers-guide/presentation-overview.md` line 29.
- Fix `docs/developers-guide/implementing-data-types.md` line 430.
- Fix `docs/glossary.md` line 369.
- Re-run the two greps from *The measured inventory* and record the result: the only `.NET Framework` left in the guides should be the three historical sentences, and no `application domain` at all.
- Run the link and size checks and compare with the baseline above.
- In the handoff, list the three kept sentences and the reason each was kept, so the review pass does not read them as misses, and say that the wider "make the guides describe 4.0" sweep remains unsurveyed.
