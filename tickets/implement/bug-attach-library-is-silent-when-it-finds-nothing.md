description: Telling the server to bring an application in from a folder reports success even when it found nothing there, so a deployment can finish cleanly with the application not installed; make that step fail and say which file it looked for.
architecture: docs/modernization-plan.md#ws2-engine-and-server-port
files: src/engine/Server/Runtime.Instructions/LibraryNodes.cs, src/engine/Server/Schema/LibraryUtility.cs, src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs, src/engine/DAE/Schema/SchemaException.cs, src/engine/DAE/Schema/SchemaException.resx, tests/DAE.Server.Tests/LibraryAttachTest.cs, docs/migration-notes.md, docs/architecture/libraries-and-class-loading.md
difficulty: medium
repro: verified
----
## What is wrong

A Dataphor *library* is the folder an application ships in: `<Name>/` holding the descriptor `<Name>.d4l` and the application's documents. `AttachLibrary(AName, ADirectory)` is the D4 operator a deployment calls to tell a running server about such a folder. When that folder holds no descriptor for the name it was given, the operator **does nothing and raises nothing** - the caller is told the attach succeeded and the library is not in the server's list. A deployment script, or an installer, then goes on to its next step with the application not installed.

Two ways a deployment reaches that silence:

- the directory is right but holds no `<Name>.d4l` (wrong folder, or a copy that did not finish);
- the folder's name and the name being attached differ. The descriptor's file name is built from the *name the operator was asked for* and never from what the folder holds, so `AttachLibrary('AcmeApp', '...\AcmeApp-v2')` looks for `AcmeApp-v2\AcmeApp.d4l`, finds nothing, and is silent - with `AcmeApp-v2\AcmeApp-v2.d4l` sitting right there.

Both are reachable from the development environment as well as from a script: the `AttachLibrary` catalog view's insert handler (`src/engine/DAE/Schema/SystemCatalog.d4:1283`) calls the same operator from the "Attach Library" form, so a user types a name and a directory, the form reports success, and nothing was attached. The handler catches nothing, so an error raised in the operator reaches the form on its own.

The engine is already inconsistent about this: `AttachLibraries` (the plural, directory-scanning operator) pointed at a directory that does not exist *does* raise, and the message names the path (`AttachLibrariesOnADirectoryThatDoesNotExistReportsThePath`). A mistyped path is diagnosed in one operator and swallowed in the other.

**Owner decision (2026-11-30):** proceed; this has bitten in practice.

## What the fix has to work around

The silence is in a method the server also uses while starting up - `LibraryUtility.AttachLibrary(Program program, string libraryName, string libraryDirectory, bool isAttached)` at `src/engine/Server/Schema/LibraryUtility.cs:335`. It resolves the descriptor through `GetAvailableLibrary`, which answers null when the `.d4l` is absent, and then returns without complaint. It has exactly two callers:

- `SystemAttachLibraryNode.InternalExecute` (`src/engine/Server/Runtime.Instructions/LibraryNodes.cs:258`), with `isAttached: false` - the operator path, which must start raising;
- `ServerCatalogDeviceSession.AttachLibraries()` (`src/engine/Server/Device.Catalog/ServerCatalogDeviceSession.cs:983`), with `isAttached: true` - the start-up path, which runs inside `Server.InternalInitializeCatalog` (`src/engine/Server/Server/Server.cs:852`) over every directory the catalog store recorded. An error raised there would stop the server from starting, which is worse than the problem being fixed.

That the start-up path is tolerant today is verified, not assumed: `AServerStartsWhenARecordedLibraryDirectoryHasGone` in `tests/DAE.Server.Tests/LibraryAttachTest.cs` (added by the fix stage of this ticket, passing at HEAD) attaches a library, stops the server, takes its descriptor away, and shows that the next start succeeds, that the library is simply absent, and that the recorded directory survives so that restoring the folder brings the library back. **Do not break that test.**

## Expected behaviour

- `AttachLibrary(AName, ADirectory)` raises when `ADirectory` holds no descriptor for `AName`, and the message names the file it looked for, so that the mismatched-folder-name case diagnoses itself. Nothing is changed before the error is raised - nothing is changed at that point anyway, since resolving the descriptor is the first thing the operator does.
- A server start still tolerates a recorded directory whose descriptor has gone, and now writes one warning per library it could not re-attach to the instance log rather than dropping it silently. `Engine.StartLog()` runs before `InternalStart()`, so the log is open by the time `AttachLibraries()` runs; a server with logging off writes nothing, as with every other log line.
- `AttachLibraries(ADirectory)` - the plural operator - is **unchanged**. It is a scan: a sub-folder with no descriptor under its own name is not a library, and skipping it is the point. `AttachLibrariesAttachesWhatIsNewAndSkipsWhatIsAlreadyThere` pins that.
- Attaching a name the catalog already has stays a silent no-op. See *What this ticket deliberately leaves alone*.

## Shape of the change

Separate the two callers in `LibraryUtility` rather than putting the decision in a flag:

```csharp
/// <summary>Attaches the library named by libraryName from libraryDirectory, raising if that directory holds no descriptor for it. The operator path.</summary>
public static void AttachLibraryFromDirectory(Program program, string libraryName, string libraryDirectory)

/// <summary>Attaches as above, answering false and attaching nothing where the directory holds no descriptor for the library. The start-up path, which must not raise.</summary>
public static bool TryAttachLibrary(Program program, string libraryName, string libraryDirectory, bool isAttached)
```

`TryAttachLibrary` carries what the existing four-argument method does, and answers whether a *descriptor was found* - not whether a library was added, because a library already in the catalog is a no-op and not a failure. Keep the existing `public static void AttachLibrary(Program, string, string, bool)` with its signature intact, delegating to `TryAttachLibrary` and ignoring the result, so that an extension calling it still compiles and still behaves as it did; say in its documentation comment which of the two new methods a new caller wants. The overload that takes a `Schema.Library` is untouched.

`SystemAttachLibraryNode` then calls `AttachLibraryFromDirectory`, and `ServerCatalogDeviceSession.AttachLibraries()` calls `TryAttachLibrary` and logs a warning when it answers false - `ServerSession.Server` is the `Engine`, which has `LogMessage(LogEntryType entryType, string description)`, and that file already has `using Alphora.Dataphor.DAE.Server;`. The warning should name the library, the recorded directory and the descriptor file, and say that the library is not in the catalog for this run and that the recorded directory is kept.

### The new error code

The next free code in `Alphora.Dataphor.DAE.Schema.SchemaException.Codes` is **113252** (113251 is the last one today). Add it to `src/engine/DAE/Schema/SchemaException.cs` with the documentation comment the file's other codes carry, and its message to `src/engine/DAE/Schema/SchemaException.resx`. Proposed name and text:

```
/// <summary>Error code 113252: "Library "{0}" cannot be attached because the library descriptor "{1}" was not found."</summary>
LibraryDescriptorNotFound = 113252,
```

with `{1}` the full path the engine looked at - `Path.Combine(libraryDirectory, GetFileName(libraryName))` - which is what makes the folder-name mismatch legible (`...\AcmeApp-v2\AcmeApp.d4l`).

`docs/reference/error-codes.md` lists **prefixes**, not individual codes, and prefix 113 is already allocated to `SchemaException`, so that page needs no edit. Do not add an individual-code table to it.

## What this ticket deliberately leaves alone

`AttachLibrary` on a name the catalog already holds does nothing and raises nothing, **even when the directory given differs from the one recorded** - so a deployment that re-points a library at a new folder is told it succeeded while the catalog keeps the old folder. That is the same family of silence, at the same code site, and it is deliberately *not* changed here: the owner's decision covers the missing-descriptor case, and raising on an attach of something already attached would break a deployment script that attaches optimistically before registering, which is the contract the plural operator's skip branch relies on. Record it where the next reader meets it - a `NOTE:` comment at the `ContainsName` branch in `TryAttachLibrary`, saying what is left silent, why, and the revisit condition (a deployment that needs to re-point a library at a new folder, which today has to detach first) - and pin the silence with the test listed below so that it is not changed by accident.

## Tests

In `tests/DAE.Server.Tests/LibraryAttachTest.cs`. The fixture's remarks explain why this ground is C# and not a D4 coverage script: both attach operators take a server-side directory path and a script has no way to learn one.

- Re-point `AttachingFromADirectoryWithNoDescriptorDoesNothing` and `AttachingALibraryUnderTheWrongNameDoesNothing` at the new behaviour - they are this bug's reproduction and currently pin the silence. Each should catch the error, find `SchemaException` 113252 in the chain (with `FindError`, as `AttachLibrariesOnADirectoryThatDoesNotExistReportsThePath` does), assert that the message names the descriptor file it looked for, and still assert that nothing was attached. Rename them to say what they now hold. In the wrong-name case the message must name `<folder>\AttachMisnamed.d4l` - the file built from the name asked for - because that is the diagnostic the mistake needs.
- Leave `AServerStartsWhenARecordedLibraryDirectoryHasGone` passing unchanged. It is the constraint on the whole change. One thing it deliberately does not assert is the new warning, because the test server runs with logging off (`TestServerInstance` takes `LoggingEnabled` from `TestEnvironment.LoggingEnabled`) and turning it on would have the fixture write the machine's event log.
- Add one case for the silence left alone above: attach a library, copy its folder to a second path that also holds a descriptor under that name, attach the same name again from the copy, and assert that it raises nothing and that the recorded directory is still the first one. One test, pinning the branch the `NOTE:` explains.

## Documentation

- `docs/migration-notes.md`, section *D4, catalog and libraries*: a `done` entry saying that `AttachLibrary` - and an insert into the `System.AttachLibrary` catalog view, which runs the same operator, so the development environment's "Attach Library" form too - now raises 113252 instead of doing nothing when the directory holds no descriptor for the name, naming the file it looked for; that the commonest way to meet it is a folder whose name differs from the library's, because the descriptor's name comes from the name asked for; that `AttachLibraries` and a server's own start-up re-attach are unchanged, the latter now logging a warning for each recorded directory it could not use; and that `LibraryUtility` has two new public methods while the existing four-argument `AttachLibrary` keeps its signature and its tolerance. "What to do": a deployment that attached optimistically over several candidate folders must now pick the folder, or attach inside a handler.
- `docs/architecture/libraries-and-class-loading.md`: a short paragraph - led by a bold sentence, as the page's other paragraphs are - on attaching a library from a folder of its own: what `AttachLibrary` records (`SetLibraryDirectory`), that the operator raises when the descriptor is not there while the start-up re-attach stays tolerant and logs, and that the plural operator is a scan which skips. The page is at 1,270 words of its 1,500 cap (measured 2026-11-30 with `wc -w`), so there is room for roughly 150 words and no more. Run `python tools/docs-size-check/check_size.py` after editing it.

## Tests to run

Build first (`dotnet build Dataphor.slnx`), then the fixture and its neighbours:

```
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LibraryAttachTest" --logger "console;verbosity=normal"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~LibraryLoadingTest|FullyQualifiedName~LibraryUpgrade|Name=Library" --logger "console;verbosity=normal"
```

The second command covers the other library fixtures and the `Library` coverage script, which go through `LibraryUtility` and the catalog's library views. Name the filters you actually ran in the handoff. The attach fixture took 33 seconds on its own (measured 2026-11-30, Debug, slow machine).

## TODO

- Add `SchemaException.Codes.LibraryDescriptorNotFound = 113252` with its documentation comment, and its message in `SchemaException.resx`.
- In `LibraryUtility`, add `TryAttachLibrary(Program, string, string, bool)` carrying the existing body and answering whether a descriptor was found, and `AttachLibraryFromDirectory(Program, string, string)` raising 113252 when it was not; keep the existing four-argument `AttachLibrary` delegating to `TryAttachLibrary`, with a comment saying which method a new caller wants.
- Add the `NOTE:` comment at the `ContainsName` branch recording the attach-over-an-attached-library silence that is deliberately kept, with its revisit condition.
- Point `SystemAttachLibraryNode` at `AttachLibraryFromDirectory`. Leave `SystemAttachLibrariesNode` alone.
- Have `ServerCatalogDeviceSession.AttachLibraries()` call `TryAttachLibrary` and log a warning naming the library, the recorded directory and the descriptor file when it answers false.
- Re-point `AttachingFromADirectoryWithNoDescriptorDoesNothing` and `AttachingALibraryUnderTheWrongNameDoesNothing` at the new behaviour, asserting code 113252 and the descriptor path in the message, and rename them to match.
- Add the case that pins the silent no-op when the name is already attached from another folder.
- Add the `docs/migration-notes.md` entry and the `docs/architecture/libraries-and-class-loading.md` paragraph, and run `python tools/docs-size-check/check_size.py`.
- Build, run the two test commands above, and say in the handoff what you ran and anything you left for the reviewer.
