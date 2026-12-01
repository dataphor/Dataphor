description: Telling the server to bring an application in from a folder now fails, naming the file it looked for, instead of reporting success when it found nothing there.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/Server/Schema/LibraryUtility.cs, src/engine/Server/Runtime.Instructions/LibraryNodes.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, src/engine/DAE/Schema/SchemaException.cs, src/engine/DAE/Schema/SchemaException.resx, tests/DAE.Server.Tests/LibraryAttachTest.cs, docs/migration-notes.md, docs/architecture/libraries-and-class-loading.md
difficulty: medium
----
## What changed

`AttachLibrary(AName, ADirectory)` - the D4 operator a deployment calls to tell a running server about an application's folder - used to do nothing and raise nothing when that folder held no `<AName>.d4l` descriptor, so an installer was told it succeeded with the application not installed. It now raises, and the message names the file it looked for.

The fix separates the two callers of the one tolerant method rather than threading a flag through it. `src/engine/Server/Schema/LibraryUtility.cs`:

- `TryAttachLibrary(Program, string libraryName, string libraryDirectory, bool isAttached)` carries what the old four-argument `AttachLibrary` did and answers whether a **descriptor was found** - not whether a library was added, because a library the catalog already has is a no-op and not a failure.
- `AttachLibraryFromDirectory(Program, string libraryName, string libraryDirectory)` calls it and raises `SchemaException` 113252 when it answers false, with the library name and `Path.Combine(libraryDirectory, GetFileName(libraryName))`. Nothing has been changed by the time it raises - resolving the descriptor is the first thing that happens.
- The existing `public static void AttachLibrary(Program, string, string, bool)` keeps its signature and its tolerance, delegating to `TryAttachLibrary` and ignoring the result, so an extension compiled against it still works; its documentation comment says which of the two new methods a new caller wants. The `Schema.Library` overload is untouched.

`SystemAttachLibraryNode.InternalExecute` now calls `AttachLibraryFromDirectory`. `ServerCatalogDeviceSession.AttachLibraries()` - the start-up re-attach - calls `TryAttachLibrary` and, when it answers false, calls a new private `LogMissingLibraryDescriptor` which writes one `LogEntryType.Warning` line naming the library, the recorded directory and the descriptor file, and saying that the library is not in the catalog for this run while the recorded directory is kept. `SystemAttachLibrariesNode` (the plural, scanning operator) is untouched.

New error code 113252 `LibraryDescriptorNotFound`, "Library "{0}" cannot be attached because the library descriptor "{1}" was not found.", in `SchemaException.cs` and `SchemaException.resx`. `docs/reference/error-codes.md` lists prefixes only and prefix 113 is already allocated to `SchemaException`, so it needed no edit (verified: its only 113 row is the prefix row at line 22).

## Use cases to check

- **The folder is right but the descriptor is not there** (a copy that did not finish, or the wrong folder): `AttachLibrary('X', 'C:\Deploy\Empty')` raises 113252 naming `C:\Deploy\Empty\X.d4l`.
- **The folder's name and the library's name differ** - the mistake a deployment actually makes. `AttachLibrary('AcmeApp', '...\AcmeApp-v2')` names `...\AcmeApp-v2\AcmeApp.d4l` in the error, which is the file the engine looked for, *not* the `AcmeApp-v2.d4l` sitting beside it. That juxtaposition is the whole diagnostic; a reviewer should satisfy themselves the message is the one asked for and not the file on disk.
- **From the development environment, not only a script.** The `System.AttachLibrary` catalog view's insert handler (`src/engine/DAE/Schema/SystemCatalog.d4:1283`) calls the same operator from Dataphoria's "Attach Library" form and catches nothing, so the error reaches the form. Not exercised by a test here - no UI test drives that form - so this is read-from-the-code, not observed.
- **A server still starts when a recorded deployment folder has gone.** This is the constraint the whole change had to work around: the re-attach runs inside `Server.InternalInitializeCatalog`, so raising there would stop the server booting. `AServerStartsWhenARecordedLibraryDirectoryHasGone` is unchanged and still passes.
- **The plural operator still scans and skips.** `AttachLibraries(ADirectory)` over a directory with a non-library sub-folder, or a library the catalog already has, is unchanged.
- **An already-attached name is still a silent no-op**, even from a different folder.

## Tests

| Test | What it verifies |
|---|---|
| `AttachingFromADirectoryWithNoDescriptorRaisesAndNamesTheDescriptor` (renamed from `...DoesNothing`) | This bug's reproduction, first half: the operator raises 113252 (found with `FindError` through the chain), the message contains the descriptor path it looked for, and nothing was attached. |
| `AttachingALibraryUnderTheWrongNameNamesTheDescriptorItLookedFor` (renamed from `...DoesNothing`) | The reproduction's second half: the message names `<folder>\AttachMisnamed.d4l` - built from the name asked for - and neither that name nor the name on disk is attached. |
| `AttachingAnAlreadyAttachedLibraryFromAnotherFolderIsSilentAndKeepsTheFirstFolder` (new) | Pins the silence deliberately kept: a second attach of the same name from a second folder that *does* hold a valid descriptor raises nothing and leaves the recorded directory at the first folder. |

No test asserts the new start-up warning: the test server runs with logging off (`TestServerInstance` takes `LoggingEnabled` from `TestEnvironment.LoggingEnabled`) and turning it on would have the fixture write the machine's event log. That is stated in `AServerStartsWhenARecordedLibraryDirectoryHasGone`'s remarks so the next reader does not go looking. **This is the one behaviour in the change that is not covered by a test** - the warning's text and the fact that it is emitted at all were verified by reading, not by running.

`AServerStartsWhenARecordedLibraryDirectoryHasGone`'s body is unchanged; its doc comment was edited, because it described "the two silent cases below" which are no longer silent.

## Accepted tradeoff recorded in the code

`NOTE:` at the `ContainsName` branch in `LibraryUtility.TryAttachLibrary`: attaching a name the catalog already holds does nothing and says nothing even when the directory given differs from the one recorded, so a deployment that re-points a library at a new folder is told it succeeded while the catalog keeps the old folder. Kept silent because the plural operator's skip relies on it and because a deployment script may attach optimistically before registering; revisit condition is a deployment that needs to re-point a library at a new folder, which today has to detach first. Same family of silence, same code site, deliberately out of scope per the ticket.

## Documentation

- `docs/migration-notes.md`, *D4, catalog and libraries*: a `done` row for 113252 - what raises, that the catalog view and so Dataphoria's form raise too, the folder-name mismatch as the commonest cause, what is unchanged (plural operator, already-attached no-op, start-up tolerance plus its new warning), the two new `LibraryUtility` methods and the kept signature; "what to do" covers the optimistic-attach deployment and new extension code.
- `docs/architecture/libraries-and-class-loading.md`: a bold-led paragraph on attaching from a folder of its own. The page was 1,270 words and is now **1,468** of its 1,500 cap - `python tools/docs-size-check/check_size.py` reports "23 files checked, 0 over the limit". That leaves only ~30 words of headroom; a reviewer who wants to add to that page should expect to split it instead.

## What I ran

```
dotnet build Dataphor.slnx                                    # 0 errors, 204 warnings (all pre-existing)
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LibraryAttachTest"   # 10/10 passed, 36 s
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~Library"             # 117 tests: 113 passed, 4 skipped (needs-database-server), 3.0 min
```

The second filter is wider than the one the implement ticket named (`FullyQualifiedName~LibraryLoadingTest|FullyQualifiedName~LibraryUpgrade|Name=Library`): I ran that one first - 10/10 passed - and then noticed `Name=Library` matched no coverage script, so I widened it to `~Library`, which picks up `LibraryAdministration.d4`, `LibraryCoverage.d4`, `LibraryRename.d4`, `LibraryFilesCoverage.d4` and the `System.*Library` goldens as well. No pre-existing failures surfaced; `tickets/.pre-existing-error.md` was not written.

## For the reviewer

- The error's `{1}` is a server-side absolute path, which is what makes the mismatch legible, and `AttachLibraries` already reports paths the same way (`AttachLibrariesOnADirectoryThatDoesNotExistReportsThePath`). Worth a second opinion on whether that is acceptable to surface to a remote client - it is consistent with what is already there, but this change widens where it happens.
- `LogMissingLibraryDescriptor` lives in `ServerCatalogDeviceSession` next to `AttachLibraries()` rather than in `LibraryUtility`, so `LibraryUtility` has no opinion about logging. `System.IO.Path` is fully qualified there because that file does not import `System.IO`.
- The three-way split (`AttachLibrary` kept / `AttachLibraryFromDirectory` / `TryAttachLibrary`) leaves a method whose only purpose is compatibility. It is two lines, it is documented as such, and dropping it would be a public-surface break; the migration note says existing extension code needs no change.
