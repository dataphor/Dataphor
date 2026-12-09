description: The library that provides internet features used to need the user interface library installed first, because its setup script quietly borrowed something from it. The one piece of setup that needed it now lives in the setup script itself, so the library installs on its own.
architecture: docs/modernization-plan.md#ws7-devices-and-libraries
files: libraries/System.Internet/Documents/Register.d4, tests/DAE.Server.Tests/LibraryLoadingTest.cs, tests/DAE.Server.Tests/FrontendFixture.cs, tests/DAE.Server.Tests/JSONObjectConveyorTest.cs, tests/DAE.Server.Tests/SamplesCorpusTest.cs, tests/DAE.Server.Tests/LiveDeviceTest.cs, tests/DAE.Server.Tests/LivePGSQLDeviceTest.cs, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv, docs/reference/libraries/README.md, docs/reference/libraries/System.Internet.md, docs/modernization-plan.md
difficulty: easy
----
## What changed

`libraries/System.Internet/Documents/Register.d4` used to end with two lines that ran a second document through an operator the `Frontend` library defines:

```
// Register Dynamic type
ExecuteScript("System.Internet", "Dynamic");
```

The library's descriptor declares one requisite, `System`, so whether `System.Internet` registered at all depended on what else the server happened to have registered first. Those two lines are gone and the whole of `Documents/Dynamic.d4` now sits in their place; `Documents/Dynamic.d4` is deleted. No grants were added - the twenty-two ungranted objects are `bug-internet-rest-and-json-operators-are-admin-only`, deliberately out of scope here, and adding them would have destroyed the catalog comparison below.

The splice was done by script on the file's bytes, so `Register.d4` is still CRLF with no byte-order mark (checked after writing). `Documents/DynamicMusings.d4` is untouched.

## How to check this is right

The whole claim is that this is a text move with no catalog consequence. The comparison that establishes it was re-run after the edit, over copies of `artifacts/layout/debug/Libraries` with `DATAPHOR_INSTANCE_DIRECTORY` pointed at the matching instance folder:

- **Baseline**: unpatched library copy, registering `SimpleDevice`, `Frontend`, `System.Internet` in that order. All three report *Statement executed successfully*.
- **Patched**: the library as it now stands, `EnsureLibraryRegistered('System.Internet');` with nothing else registered. *Statement executed successfully* - so the library registers on its own, which is the whole point of the ticket.
- **The type works** on the patched instance: `System.Internet.ToInteger(System.Internet.Get(System.Internet.Dynamic("{""a"":17}"), "a"))` gives `17`, and `System.Internet.Dynamic("{""a"":17}").AsString` gives the JSON back. (`d4 eval` takes a single expression and has no `SetLibrary`, hence the qualified names.)
- **The catalog is the same**: `(Objects where Library_Name = "System.Internet" over { Name }) union (Rights where Name like "System.Internet%" over { Name }) order by { Name }` returns **457 names** on both instances, identical once runs of six or more digits are normalised away - the generated object IDs inside the right names differ because the baseline allocates IDs after two other libraries. (The implement ticket predicted 460; 457 is what the query actually returns, and the figure that matters is that the two agree.)

The dumps and both instance folders were written under the session scratchpad, not the repository.

## Tests

| Test | What it verifies |
|---|---|
| `LibraryLoadingTest.InternetLibraryRegistersWithoutTheFrontendLibrary` | `EnsureLibraryRegistered('System.Internet')` succeeds on a server whose layout copy does not contain the `Frontend` library at all. This is the bug's reproduction. |

It was confirmed to fail before the fix: the original `Register.d4` and `Dynamic.d4` were put back into `artifacts/layout/debug/Libraries/System.Internet/Documents/` (the tree was not touched), the arm ran and failed with the operator-resolution error, and the layout was then restored. Nothing else was added - every other change here is a comment or a library-list deletion, which the existing fixtures already cover.

`"System.Internet"` went into `LibraryLoadingTest.Libraries` only, not `LibrariesToRegister`, so the arm does the registering itself. The fixture's summary now says what all five arms have in common - each registers one library out of the layout with nothing else in reach - and the `LibraryAssemblyResolver` paragraph was kept, scoped to the two probe arms.

## Workarounds removed

- `FrontendFixture.FrontendLibraries`: the Frontend-before-System.Internet clause is gone; the remark keeps the part that still holds (every library's requisites precede it in the list, so `EnsureLibraryRegistered` never pulls one in). The list order itself is unchanged.
- `JSONObjectConveyorTest.InternetLibraries`: cut from four libraries to one, `System.Internet`. `System.Platform`, `Frontend` and `SimpleDevice` were all there for the ordering workaround, and the fixture needs nothing but the `Dynamic` type. Verified by running the fixture.
- `SamplesCorpusTest.Register`: the Frontend hoist is gone, and with it the now-unused `FrontendLibraryName` constant and `Register`'s now-unused `closure` parameter. The `NOTE:` about upgrade scripts is untouched.
- `LiveDeviceTest` and `LivePGSQLDeviceTest`: comment only. The `MSSQLDevice` explanation in the PostgreSQL one is kept; both library lists are unchanged, `Frontend` still first.

## Documentation

- `docs/migration-notes/catalog-and-libraries.md`: one row added, with `Look for` naming `System.Internet`, `ExecuteScript`, `Dynamic`. The page is now at 3,717 words of its 4,000-word cap. A matching line was added to `tools/docs-migration-notes/pages.tsv` (key `7198d1b306d4`) - without it `check_notes.py` reports the entry as unkeyed.
- Three tracked documents named the deleted file and were corrected: `docs/reference/libraries/README.md` (its "the authoritative list is the library's own D4" sentence), `docs/reference/libraries/System.Internet.md` (the row saying which script registers the `Dynamic` type), and `docs/modernization-plan.md` Q7 (which records where the four `FHIRCore.*` class names appear in comments - still true, now in `Register.d4`). The implement ticket did not list these; they were found by grep and are the only tracked references left.
- `python tools/docs-migration-notes/check_notes.py` → *298 entries on 25 pages, 0 errors*. `python tools/docs-size-check/check_size.py` → *49 files checked, 0 over the limit*.

## Build and tests run

`dotnet build Dataphor.slnx` → 0 errors (203 warnings, all pre-existing).

```
dotnet test tests/DAE.Server.Tests/DAE.Server.Tests.csproj --no-build --filter "FullyQualifiedName~LibraryLoadingTest|FullyQualifiedName~JSONObjectConveyorTest|FullyQualifiedName~FormDocumentCorpusTest|FullyQualifiedName~FormCustomizationTest|FullyQualifiedName~FrontendDerivationGoldenTest|FullyQualifiedName~SamplesCorpusTest|FullyQualifiedName~EngineResourceTest"
```

→ 135 passed, 0 failed, 1 m 2 s. No pre-existing failures surfaced, so no `.pre-existing-error.md` was written.

The filter includes `FrontendDerivationGoldenTest`; `FormDocumentCorpusTest` matched nothing, because the two fixtures deriving from `FrontendFixture` are `FormCustomizationTest` and `FrontendDerivationGoldenTest` (`FrontendFixture` is otherwise referenced only for its static `FlattenMessages` helper). A grep for `FrontendFixture` and `FrontendLibraries` across `tests/` confirms nothing else consumes the list.

## Known gaps for review

- **`LiveDeviceTest` and `LivePGSQLDeviceTest` were not run**: both need a live SQL Server / PostgreSQL and the change to each is a doc comment. Worth a reviewer's eye on the comment wording, not a run.
- **`tests/UI.Tests/WindowsClientSmokeTest.cs` line 180** mentions `FrontendFixture` as precedent for pulling in `SimpleDevice`. It never named this bug and `SimpleDevice` is there for Frontend's own registration, which is unaffected, so it was left alone - but a reviewer may want to confirm that reading.
- **No test covers the `Dynamic` type being created by `Register.d4` rather than by a separate document.** `JSONObjectConveyorTest` exercises the type on a server carrying only `System.Internet`, which is the closest thing to it, and the catalog comparison above is the real evidence. A reviewer who wants that pinned harder has the comparison commands in this ticket.
- **The layout can keep a deleted file.** `artifacts/layout/debug/Libraries/System.Internet/Documents/` was checked and holds only `DynamicMusings.d4` and `Register.d4`, so no stale `Dynamic.d4` is in play here - but a reviewer on a different machine should check that folder before trusting an odd result.
