description: Installing the library that provides internet features fails unless the user interface library happens to have been installed first, because its setup script quietly uses something that library provides. Move the one piece of setup that needed it into the setup script itself, so the library installs on its own.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/System.Internet/Documents/Register.d4, libraries/System.Internet/Documents/Dynamic.d4, tests/DAE.Server.Tests/LibraryLoadingTest.cs, tests/DAE.Server.Tests/FrontendFixture.cs, tests/DAE.Server.Tests/JSONObjectConveyorTest.cs, tests/DAE.Server.Tests/SamplesCorpusTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/catalog-and-libraries.md
difficulty: easy
repro: verified
----
## What is wrong

Registering the `System.Internet` library on a server that has not already registered `Frontend` fails. Its registration script, `libraries/System.Internet/Documents/Register.d4`, ends with

```
// Register Dynamic type
ExecuteScript("System.Internet", "Dynamic");
```

`ExecuteScript(Name, Name)` belongs to the `Frontend` library (`libraries/Frontend/Documents/Register.d4` line 445), but `libraries/System.Internet/System.Internet.d4l` declares one requisite only, `System`. So whether the library registers depends on what else is already registered.

Reproduced at HEAD on 2026-12-09, with the debug layout and a copy of its `Libraries` folder:

```
dataphor d4 run --in-process --instance repro1 --library-directory <copy> --instance-directory <temp> --script "EnsureLibraryRegistered('System.Internet');"
Exceptions occurred while attempting to run the registration script for library "System.Internet".
  caused by: Unable to resolve operator reference "ExecuteScript" with signature "(System.String, System.String)".
```

## The fix, and why this one

Three options were weighed in the `fix/` ticket: declare `Frontend` as a requisite, inline the `Dynamic` document into the registration script, or add a `System`-library `ExecuteScript`. **Inline it.** Declaring `Frontend` would mean a server cannot have the internet library without the whole user-interface layer, which is a real loss for a headless deployment; a new `System` operator adds to a compatibility surface for no gain. Inlining removes the dependency outright and the library keeps its one declared requisite.

Nothing is lost by the move, because the engine does not use the document mechanism to run a registration script at all: `src/engine/Server/Schema/LibraryUtility.cs` line 615 reads `Documents/Register.d4` off disk and hands the text to `RunScript` with the library as the current library. `ExecuteScript` (`libraries/Frontend/Source/Operators/Operators.cs` line 289) loads the named document through the Frontend device and runs it on the same process with the same current library - so the objects the `Dynamic` script creates already belong to `System.Internet`, and they still do when the text sits in `Register.d4`.

Nothing else runs the document: the call at `Register.d4` line 282 is the only reference to it anywhere in the tree, and the library's two upgrade scripts are XML-table work that never mentions it. `Documents/DynamicMusings.d4` is unreferenced notes and stays as it is.

### What was measured

The splice was applied to a *copy* of the layout's `Libraries` folder - the tree was not touched - and the result compared against a baseline instance that registered `SimpleDevice`, `Frontend` and `System.Internet` in that order:

- the patched library registers on its own: `EnsureLibraryRegistered('System.Internet');` with nothing else registered reports *Statement executed successfully*;
- the type works: `SetLibrary('System.Internet')` then `Dynamic('{"a":17}').Get('a').ToInteger()` gives `17`, and reading `AsString` gives the JSON back;
- the catalog is the same: the 460 names in `Objects where Library_Name = 'System.Internet'` unioned with `Rights where Name like 'System.Internet%'` are identical between baseline and patched once the generated object IDs inside the right names are normalised away (the two instances allocate different IDs because the baseline registers two other libraries first).

So this is a text move with no catalog consequence, which is also what makes it reviewable: if the comparison above still holds after the edit, the move is right.

## Do not add grants in this ticket

Twenty-two of the library's objects have no `grant usage ... to role User`: the six REST operators at the end of `Register.d4` (`GetByKey`, `Get`, `Post`, `Put`, `Patch`, `Delete`) and all sixteen objects in `Dynamic.d4` (the `Dynamic` type and its fifteen operators). Every other object in the library grants. An ordinary user therefore cannot call them - verified from a non-admin account: *User "u1" does not have access to right "System.Internet.Dynamic0000002860Execute"*, and the same for `System.Internet.Get...Execute`.

That is a separate defect, filed as `bug-internet-rest-and-json-operators-are-admin-only`, because adding rights to role `User` changes a security surface and wants its own decision. Keep this ticket a pure text move: adding grants here would also destroy the catalog comparison that makes it safe.

## Byte-level detail

`Documents/Register.d4` and `Documents/Dynamic.d4` are both CRLF with no byte-order mark. The last two lines of `Register.d4` are exactly

```
// Register Dynamic type
ExecuteScript("System.Internet", "Dynamic");
```

preceded by a blank line, and `Dynamic.d4` opens with its own `/* Dynamic object support */` comment, so replacing those two lines with the whole of `Dynamic.d4` reads correctly with no re-wording. Keep CRLF and keep the file free of a byte-order mark.

## The reproduction test

`tests/DAE.Server.Tests/LibraryLoadingTest.cs` is the right home and costs no new server. Its `Libraries` property names the library folders `TestServerInstance` copies for the fixture, and `Frontend` is not among them - so a `System.Internet` arm there runs on a server where the Frontend library is not merely unregistered but absent, which is the strongest form of the isolation this bug is about. Its four existing arms are all of the shape "library X registers out of the layout with nothing else in reach", so widen the fixture summary from the assembly resolver to that, and keep the resolver paragraph for the two probe arms.

The arm: add `"System.Internet"` to `Libraries` (not to `LibrariesToRegister`) and assert `EnsureLibraryRegistered('System.Internet');` does not throw. Confirm it fails before the `Register.d4` edit and passes after - a test that passes either way is not the reproduction.

## Workarounds to remove

Five fixtures carry a workaround or a comment naming this slug. All five should stop mentioning it:

- `tests/DAE.Server.Tests/FrontendFixture.cs` line 31: `Frontend` is deliberately ordered before `System.Internet` in `FrontendLibraries`. The ordering can go - but read the rest of that remark first, which also says every library's requisites precede it in the list, and keep whatever of that still holds.
- `tests/DAE.Server.Tests/JSONObjectConveyorTest.cs` line 37: the same ordering in `InternetLibraries`, with the same remark. `SimpleDevice` is in that set for Frontend's sake; once the ordering requirement is gone, check whether that fixture still needs `Frontend` and `SimpleDevice` at all and drop them from the list if it does not - a smaller library set is a faster fixture. Run the fixture to be sure.
- `tests/DAE.Server.Tests/SamplesCorpusTest.cs` line 276: `Register` registers `Frontend` first whenever the sample's closure contains it. That hoist and its explanation go; the `NOTE:` about upgrade scripts below it stays.
- `tests/DAE.Server.Tests/LiveDeviceTest.cs` line 109 and `tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs` line 78: comment only - neither list contains `System.Internet`, and `Frontend` is first defensively. Delete the clause about this bug and keep the rest of each remark, the `MSSQLDevice` explanation in the PostgreSQL one especially.

## Migration note

The owning page is `docs/migration-notes/catalog-and-libraries.md` - library registration and `.d4l` descriptors. It is at about 3,620 words of its 4,000-word cap, so keep the entry to one row. What an application can notice: `System.Internet` now registers on a server with no `Frontend`, and the library no longer carries a document named `Dynamic`, so `ExecuteScript('System.Internet', 'Dynamic')` from application code now fails with a document-not-found error instead of trying to create the type a second time (which already failed). `Look for`: `System.Internet`, `ExecuteScript`, `Dynamic`. `What to do`: nothing, unless a script calls that document by name.

## A caveat while testing

The layout copies a library's tracked files into `artifacts/layout/<config>/Libraries/<name>/` and a deleted file can survive there from an earlier build, which would leave a stale `Dynamic.d4` on disk. That does not affect the fix - nothing loads the document any more - but if a run behaves oddly, check what is actually in the layout folder rather than what is in the tree.

## TODO

- Replace the last two lines of `libraries/System.Internet/Documents/Register.d4` with the contents of `libraries/System.Internet/Documents/Dynamic.d4`, preserving CRLF and no byte-order mark, and delete `libraries/System.Internet/Documents/Dynamic.d4`. Add no grants.
- Add the reproduction arm to `tests/DAE.Server.Tests/LibraryLoadingTest.cs`, with `"System.Internet"` in `Libraries` only, and widen the fixture summary to match what the fixture now covers. Check the arm fails before the `Register.d4` edit.
- Remove the five workarounds and comments listed above, keeping the parts of each remark that still hold.
- Add the one-row entry to `docs/migration-notes/catalog-and-libraries.md`, then run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- Build (`dotnet build Dataphor.slnx`), then run the targeted set with a `--filter` naming them: `LibraryLoadingTest`, `JSONObjectConveyorTest`, the fixtures deriving from `FrontendFixture` (`FormDocumentCorpusTest`, `FormCustomizationTest` and the rest), `SamplesCorpusTest` and `EngineResourceTest`. Name the filters in the handoff.
- Record in the handoff whether the catalog comparison above was re-run and the figure it gave. The route is `dataphor d4 run|eval --in-process` over a copied `Libraries` folder, with `DATAPHOR_INSTANCE_DIRECTORY` set to the same instance directory.
