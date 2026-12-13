description: The user guide, the developer guide and the glossary no longer tell the reader the product runs on an old Microsoft runtime. Thirteen sentences were reworded; three mentions that are deliberately about the previous release were left alone.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/users-guide/architectural-overview.md, docs/users-guide/dataphor-server.md, docs/users-guide/deploying-the-windows-client.md, docs/developers-guide/d4-catalog.md, docs/developers-guide/dataphor-product-anatomy.md, docs/developers-guide/form-automation.md, docs/developers-guide/presentation-overview.md, docs/developers-guide/implementing-data-types.md, docs/glossary.md
difficulty: easy
----
# Review: the guides no longer describe the .NET Framework

Release 4.0 runs on .NET 10 and has no .NET Framework build. The converted 3.x guides said otherwise in 13 places; those are now reworded. Diff is 9 files, 15 insertions, 15 deletions - prose only, nothing under `src/`, `libraries/` or `tests/`.

## What changed

| Where | Now reads |
|---|---|
| `users-guide/architectural-overview.md`:29 | "built on Microsoft .NET, and release 4.0 runs on .NET 10. .NET provides a component library... capabilities of .NET such as dynamic class loading." |
| `users-guide/dataphor-server.md`:5 | "...or directly inside another .NET application." |
| `users-guide/dataphor-server.md`:78 | "...or inside another .NET application that starts it in its own process - the Dataphoria development environment, the Windows client and the `dataphor` command-line tool each can." |
| `users-guide/dataphor-server.md`:88 | dropped capital fixed: "Because the Dataphor Server is essentially..." |
| `users-guide/deploying-the-windows-client.md`:86 | clarifying clause added (see below); the ClickOnce claim itself is unchanged |
| `developers-guide/d4-catalog.md`:130 | "host language (.NET) implemented code" |
| `developers-guide/d4-catalog.md`:547 | table header `Native (.NET) Type` - the missing space after the parenthesis is fixed too |
| `developers-guide/dataphor-product-anatomy.md`:37 | "Collectively, these subsystems reside within a single operating system process." |
| `developers-guide/dataphor-product-anatomy.md`:39 | "within any .NET application, or within a Windows Service" |
| `developers-guide/dataphor-product-anatomy.md`:51 | "The CLI is a set of .NET interfaces" |
| `developers-guide/form-automation.md`:208, 229 | both table headers: `Native Representation (.NET type)` |
| `developers-guide/presentation-overview.md`:29 | "specifies a .NET type to be used" |
| `developers-guide/implementing-data-types.md`:430 | "loaded into the Dataphor Server's process, and searched for the DAERegisterAttribute" |
| `glossary.md`:369 | "as a value of type `Int32` in .NET." |

Two judgement calls worth checking:

- **The application domain is dropped, not renamed.** On .NET 10 a process has one domain and no API makes another (`AppDomain.CreateDomain` is on the removed-API list in `docs/migration-notes/extensions-platform.md`); the engine only reads `AppDomain.CurrentDomain`. So the three sentences lose the word rather than renaming it, and none of them gained a claim about how many server instances a process can hold.
- **The three hosts named at `dataphor-server.md`:78** are the ones that exist: `src/windows/Dataphoria/Dataphoria.cs`, `src/windows/Frontend.Client.Windows/Forms/ServerConnectForm.cs` and `src/hosts/Cli/*`. Verified by reading those call sites, not asserted from the ticket.
- **Dynamic class loading stays** in the architectural overview, because it is real: `docs/architecture/libraries-and-class-loading.md` owns the mechanism (`Assembly.LoadFrom` per `isassembly` file, `[DAERegister]` → `GetClasses()` → `ClassLoader.CreateObject`). No architecture text was added to the guides.

## The three mentions deliberately kept - these are not misses

| Where | Why it stays |
|---|---|
| `users-guide/deploying-the-windows-client.md`:86 | ClickOnce's install-and-update engine *is* the .NET Framework's, and that framework ships in Windows, which is precisely why the deployment mechanism needs no prerequisite (`installer/clickonce/README.md`:43 says the same). Because this sits three paragraphs under a table of .NET 10 prerequisites and is the sentence a future sweep would most likely "correct" wrongly, it gained half a sentence: "...built on the .NET Framework that ships as part of Windows - not on the .NET 10 runtime the client itself uses - so there is no prerequisite...". |
| `users-guide/deploying-the-windows-client.md`:110 | A statement about a 3.x payload, inside the section on upgrading a 3.x deployment. Untouched. |
| `users-guide/troubleshooting.md`:82 | A statement about 3.x behaviour, told so a reader who remembers 3.x does not read current behaviour as a regression. Read in place and confirmed correct; **this file is not in the diff at all**. |

## Verification

Both greps re-run after the edits:

```
grep -rn "\.NET Framework" docs/users-guide/*.md docs/developers-guide/*.md docs/glossary.md   # 3, exactly the three kept above
grep -rni "application domain" docs/users-guide/*.md docs/developers-guide/*.md                # 0
python tools/docs-link-check/check_links.py   # 566 files scanned, 4274 links checked, 0 errors, 0 pending, 18 external
python tools/docs-size-check/check_size.py    # 58 files checked, 0 over the limit, 0 excepted
```

Both checks are byte-identical to the pre-edit baseline recorded in the implement ticket, as expected: no link added or removed, and the size checker gates only `docs/architecture/` and `docs/migration-notes/`.

All nine edited files are still CRLF with no byte-order mark (measured per file after the edit). No paragraph was reflowed - each remains one long line.

**No build, no `dotnet test`.** Nothing outside `docs/` changed; `git diff --name-only` is the nine files above.

**No test, by design.** The reproduction is the grep, recorded here. Prose under `docs/` is deliberately outside `RetiredDomainTest` in `tests/UI.Tests` (its own comment explains why: prose is content a reader judges). A vocabulary guard over the guides would need an allow-list of the three historical sentences, which is more machinery than three sentences are worth.

**No migration note.** Nothing an application, a deployment script or a C# extension could notice changes.

## Known gap

The wider "make the guides describe 4.0" sweep that `docs-retire-removed-client-text` recorded - "Other 3.x-isms in the guides are untouched and unsurveyed" - **remains unsurveyed**. This ticket closed only the runtime-name instance of that class and deliberately did not grow to survey the rest. The other defect that ticket recorded, run-together headings in `docs/developers-guide/d4-comparison-with-sql.md`, is on a page this ticket does not touch and was left for the pass that owns it.

## What a reviewer should check

- Read each of the 13 reworded sentences in place for sense, not just for the absent word - the ticket warned against a replace-all, and these were written one at a time.
- The two clauses that add information rather than remove it: the ClickOnce clarification at `deploying-the-windows-client.md`:86 and the three named hosts at `dataphor-server.md`:78.
- That `docs/users-guide/troubleshooting.md` and `docs/developers-guide/scalar-type-mapping.md` are absent from the diff, and that the still-accurate vocabulary the ticket listed as out of scope (`dataphor-service.md`:335, `dataphoria-libraries.md`:39, ".NET CLR class/type") is untouched.
