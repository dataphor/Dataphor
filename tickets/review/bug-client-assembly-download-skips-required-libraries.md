description: A desktop client that had to fetch program files from the server only ever got the files of one library and silently missed the files of the libraries it depends on; that is fixed, and this is the review pass over the fix.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Server/Server/Server.cs, tests/DAE.Server.Tests/ClientFileNamesTest.cs, libraries/Frontend/Source/Operators/Operators.cs, docs/architecture/libraries-and-class-loading.md, docs/migration-notes/catalog-and-libraries.md, tools/docs-migration-notes/pages.tsv
repro: verified
difficulty: medium
----
# Review: `Server.GetFileNames` collects the required libraries' files, in load order

A desktop client holds a small engine of its own. When something in that engine names a class it has not got, the client asks the server which files it needs, downloads them into a cache folder beside the client and loads them (`LocalServer.ClassLoaderMissed`, `src/protocol/Client/Server/LocalServer.cs:481`). The server answers in `Server.GetFileNames` (`src/engine/Server/Server/Server.cs:1087`) by way of `RemoteServerProcess.GetFileNames`, which resolves the class to its library and reverses the answer so that the client loads a dependency before whatever needs it.

The answer is meant to carry the files of the class's own library **and of every library that library requires**. It did not. The walk over the required libraries read the files of the library it had been *called* with rather than the one it had just taken off its work list - three times over, in the `foreach` over file references, in the full path built for each one, and in the library name reported back - so the root library's files were re-collected once per required library and the repeats thrown away by the de-duplication. A required library's file was never named, and the client never downloaded it.

**The fix is a post-order walk.** `GetFileNames` now builds the requisite order with a new private `CollectRequiredLibraries`, which emits a library only after everything it requires, and then walks that list backwards - root first, each library ahead of its requisites - which is what the caller's reversal turns into the client's load order. The three references read `localLibrary`. The old work list is gone: correcting only the three references would have left the order wrong, because that list's "already seen" test was against what was still *pending*, so a library reachable both directly from the root and through a sibling that requires it came off the list at the shallower position, ahead of the sibling that needs it.

Nothing else moved. `RemoteServerProcess.GetFileNames` keeps its reversal, it is still the only caller, and the de-duplication is still by file name alone across libraries - which is right, because the client's cache is flat (`LocalServer.GetLocalFileName` puts every assembly in `LocalBin\<server name>\` and everything else beside the client program, and `LocalServer._filesCached` is keyed by file name too), so two libraries declaring a file of the same name could not both reach it anyway. A remark at the method now says so.

## What to exercise

`tests/DAE.Server.Tests/ClientFileNamesTest` is the reproduction, two arms, both measured against three builds of the server on this branch - the shipped code, the work list with only the three references corrected, and the fix:

| | `TestARequiredLibrarysFilesAreNamed` | `TestASharedRequisiteIsNamedAfterEverythingThatRequiresIt` |
|---|---|---|
| shipped code | fails: 0 files named | fails: 0 files named |
| three references corrected, work list kept | passes | fails: server order `low.txt`, `mid.txt`, which the caller's reversal makes `mid.txt`, `low.txt` at the client - the dependent ahead of its dependency |
| the fix | passes | passes |

That middle column is why the second arm exists: it is the half of the defect that a reader correcting the obvious typo would leave behind.

Neither arm needs a registered class. `GetFileNames` is handed a `Schema.Library` and never looks at a class - resolving a class to its library is `RemoteServerProcess.GetFileNames`' half of the work - so a library with a requisite and a file marked for a client environment is the whole scenario. The first arm uses `tests/libraries/LibraryLoadingProbe`, whose `.d4l` already marks its assembly for both `WindowsServer` and `WindowsClient` (`WindowsClient` is what the shipped client sends; see `Frontend.ClientTypes['Windows'].Environment` in `libraries/Frontend/Documents/Register.d4`), under a root library that one insert into `System.LibraryRequisites` creates. The second builds three libraries from D4 - `DownloadRoot` requiring `DownloadLow` and then `DownloadMid`, `DownloadMid` requiring `DownloadLow` - each of the latter two declaring one `WindowsClient` file whose content the case writes into the instance's library folder, because `GetFileNames` reads every file it names and `AssemblyName.GetAssemblyName` on a path that is not there throws.

**Where a reviewer should push.**

- **The fixture reaches an `internal` method by reflection.** `Server.GetFileNames` is internal to the server assembly and the repository has no `InternalsVisibleTo` convention; the fixture's helper says so and cites the precedent (`CompiledScalarExpressionTest`, `ReplCommand`). A reviewer may want the whole thing driven through `ClientStackTestFixture` instead, which stands the shipped client stack up in-process - that would cover `LocalServer.ClassLoaderMissed` and the download as well, which this fixture does not. It was not done here: it needs a library whose assembly the *host* process has not already loaded, and every library in the layout is in this process's reach, so a client-stack case would have had to build an assembly to download. Reaching the one method that was wrong is the honest smaller claim.
- **Nothing covers the client side of the change at all.** The order the server now returns is asserted at the server; that the client loads in that order is read from `ClassLoaderMissed` walking the array forward, not measured.
- **The second arm's diamond is the only graph shape covered.** A deeper chain, a library reachable by three paths, and a requisite naming a library the catalog has not got (which throws, in the fix exactly as in the shipped code) are not.

## Behaviour an administrator can notice

A required library that declares a file which is not on disk now **fails** the call where it used to be silently skipped: `FileUtility.IsAssembly` (`src/engine/Base.Windows/PathUtility.cs:42`) catches `FileLoadException` and `BadImageFormatException` and not `FileNotFoundException`, so `AssemblyName.GetAssemblyName` on a missing path propagates. That is the correct behaviour - a client cannot be sent a file the server has not got - but it is a change, and it is what the migration-notes entry is for. Nothing shipped in this repository reaches it: no shipped library marks any of its files for a client environment, their assemblies all being server-side, and `LibraryLoadingProbe` is the one exception with its file in the root library of every scenario it is used in. The defect is older than the modernization.

## Tests

- `tests/DAE.Server.Tests/ClientFileNamesTest.TestARequiredLibrarysFilesAreNamed` - a library the root requires has its client file named, with the library name, file name, `IsDotNetAssembly` and `ShouldRegister` the client acts on. The reproduction of the defect proper.
- `tests/DAE.Server.Tests/ClientFileNamesTest.TestASharedRequisiteIsNamedAfterEverythingThatRequiresIt` - the diamond: the answer puts `mid.txt` before `low.txt`, so the client loads `low.txt` first. The reproduction of the ordering half.

No test for the `NOTE:` comment or the documentation. The fixture's class name starts `Cl`, so it falls in the `C(?!a)` part of the agent test split; the two cases are about 105 ms together.

## Tripwires and notes parked

- `GetLibraryFilesNode.PopulateRequiredFiles` (`libraries/Frontend/Source/Operators/Operators.cs:467`) - a `NOTE:` saying it keeps no record of the libraries it has already walked, so a library required by several others is walked once per path to it. The result is still correct, the table de-duplicating by its `Name` key, and the ticket deliberately left its logic alone: it is the *other* implementation of the same question, behind the `Frontend.GetLibraryFiles` operator that `Frontend.Client/Session.cs` uses to pre-fetch an application's files, and it already recurses correctly - it is the evidence for what the intended behaviour is. If a deployment's requisite graph ever makes the repeated walk slow, give it a visited set as `Server.GetFileNames` has.

## Documentation

- `docs/architecture/libraries-and-class-loading.md` - the sentence saying a class-loader miss "downloads the library's files from the server" now says "the library's files, and those of the libraries it requires". The page measured 1,482 words before and **1,489 of its 1,500-word limit** after, so it has nine words of headroom; the next ticket to add a sentence here has to cut one first.
- `docs/migration-notes/catalog-and-libraries.md` - one entry, with its `tools/docs-migration-notes/pages.tsv` line (key `1c7e6c6b1cc6`). Its `Look for` cell is `` `files.filereference`, `environments.string`, `WindowsClient`, `GetFileNames` `` - the first two being what a `.d4l` an application wrote contains, the last for an extension that calls the operation. The page went from 3,253 to 3,618 words of 4,000.

## What was run

`dotnet build Dataphor.slnx --no-incremental` clean: 0 errors and 204 warnings, none of them naming any of the three changed source files (they are the pre-existing WinForms, Dataphoria and NUnit-obsolescence set). Then one targeted run, the filter the ticket named:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~ClientFileNamesTest|FullyQualifiedName~LibraryLoadingTest" --logger "console;verbosity=normal"
```

Seven cases, all passing, 9.0 s: the new fixture and `LibraryLoadingTest`, the existing fixture over library assemblies and the one whose libraries this fixture shares. `LibraryLoadingTest` prints its usual "Could not delete … LibraryLoadingTest-2" line, which is the documented behaviour of a folder holding a library assembly the process still has loaded.

Also `python tools/docs-migration-notes/check_notes.py` (261 entries on 20 pages, 0 errors), `python tools/docs-size-check/check_size.py` (44 files, 0 over the limit) and `python tools/docs-link-check/check_links.py docs` (4,165 links, 0 errors).

No regression run and no part commands - that ring is review's. The neighbouring tests a regression from this diff would show up in are the rest of the library area of `tests/DAE.Server.Tests` - `LibraryAttachTest`, `LibraryDropTransactionTest`, `LibraryUpgradeRestartTest` - and the `Library*` coverage scripts, of which `LibraryCoverage`, `LibraryDependencies` and `LibraryFilesCoverage` are the ones that touch descriptors. Worth a reviewer's eye in passing, but **already recorded**: `tests/libraries/TestFramework.Coverage.Scripts/Documents/LibraryFilesCoverage.d4` is an empty stub - five lines, all comment or blank, one of them "Include a test for out-of-process class dependencies" - and `tests/DAE.Server.Tests/coverage-manifest.json:57` already says so (`"note": "no assertions: the file holds only comments"`), as does the `TODO` beside its call in `All.Coverage.d4`. So the script whose name says it covers this subject covers nothing, and nothing in the suite reaches `Frontend.GetLibraryFiles` at all. That is a known gap this ticket did not widen and did not fill; do not re-file it. The Frontend change is a comment only. No pre-existing failure was met, and nothing was written to `tickets/.pre-existing-error.md`.
