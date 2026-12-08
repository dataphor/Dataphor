description: When a desktop client has to fetch program files from the server to use a feature, it only fetches the files belonging to the one library that feature lives in, and silently misses the files of the other libraries that one depends on.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Server/Server/Server.cs, src/engine/Server/Server/RemoteServerProcess.cs, src/protocol/Client/Server/LocalServer.cs, libraries/Frontend/Source/Operators/Operators.cs, tests/DAE.Server.Tests/InProcessTestFixture.cs, tests/libraries/LibraryLoadingProbe/LibraryLoadingProbe.d4l, docs/architecture/libraries-and-class-loading.md, docs/migration-notes/catalog-and-libraries.md
repro: verified
----
# `Server.GetFileNames` collects the wrong library's files

A desktop client can hold a small engine of its own. When something in that engine names a class it has not got - a device, a connection class, a custom node - the client asks the server which files it needs, downloads them into a cache folder beside the client, and loads them. The client side is `LocalServer.ClassLoaderMissed` (`src/protocol/Client/Server/LocalServer.cs`, around line 480); the server answers in `Server.GetFileNames` (`src/engine/Server/Server/Server.cs`, around line 1081) by way of `RemoteServerProcess.GetFileNames`, which resolves the class to its library and reverses the answer.

The answer is meant to carry the files of the class's own library **and of every library that library requires**; `RemoteServerProcess.GetFileNames`' own comment says so. `Server.GetFileNames` walks the required libraries - it keeps a work list, takes the next library off it as `localLibrary`, and adds that library's requisites to the list - but inside the loop it reads the files of the library it was *called* with rather than the one it just took off the work list, three times over: the `foreach` over file references, the full path built for each one, and the library name reported back. So the walk visits every required library and re-collects the root library's files each time, which the de-duplication check then discards. A required library's file is never returned, and the client never downloads it.

## Reproduction (verified 2026-12-08)

Measured on this branch at `4f88f5dd` with a throwaway fixture in `tests/DAE.Server.Tests`. It needs no new test library: the defect is in `Server.GetFileNames`, which is handed a `Schema.Library` and never looks at a class, so the root library needs no registered class of its own - only a requisite on a library that declares a file for the client environment. `tests/libraries/LibraryLoadingProbe` is such a library already: its `.d4l` marks `Alphora.Dataphor.Diagnostics.LibraryLoadingProbe.dll` for both `WindowsServer` and `WindowsClient`, and `WindowsClient` is exactly what the shipped client sends (`Frontend.ClientTypes['Windows'].Environment` in `libraries/Frontend/Documents/Register.d4`).

The root library is created from D4, through the catalog tables: an insert into `System.LibraryRequisites` reaches `SystemSetLibraryDescriptorNode.AddLibraryRequisite`, which creates the named library when the catalog has not got it and, because that library is not registered, does not drag the requisite into registration either. So one statement builds the whole scenario:

```
insert table { row { 'FileDownloadRoot' Library_Name, 'LibraryLoadingProbe' Required_Library_Name } } into System.LibraryRequisites;
```

`Server.GetFileNames` is `internal`, so the test calls it by reflection - the precedent the repository already uses in place of an `InternalsVisibleTo` convention, as the remarks in `CompiledScalarExpressionTest` and `ReplCommand` say:

```csharp
Schema.Library root = Instance.Server.Catalog.Libraries["FileDownloadRoot"];
MethodInfo method = typeof(Server).GetMethod("GetFileNames", BindingFlags.Instance | BindingFlags.NonPublic);
ServerFileInfos infos = (ServerFileInfos)method.Invoke(Instance.Server, new object[] { root, "WindowsClient" });
```

**Before the fix** `infos` is empty. **After** it holds one entry, `LibraryName` `LibraryLoadingProbe`, `FileName` `Alphora.Dataphor.Diagnostics.LibraryLoadingProbe.dll`.

## The order the answer has to keep

`RemoteServerProcess.GetFileNames` reverses the answer "to ensure that dependencies are loaded in the correct order", so `Server.GetFileNames` must return the root first and each library before the libraries it requires. The existing work list does not do that once it collects anything, and correcting the three references alone leaves it wrong: the list is a queue whose entries are removed as they are taken, the only "already seen" check is `libraries.Contains(name)` against what is still *pending*, and the file de-duplication keeps a file's **first** position. So a library reachable both directly from the root and through a sibling that requires it is collected at the shallower position, ahead of the sibling that needs it.

Measured the same way, with three libraries created from D4 - `DownloadRoot` requiring `DownloadLow` and then `DownloadMid`, `DownloadMid` requiring `DownloadLow`, each of the latter two declaring one `WindowsClient` file that exists on disk:

| | server order | client load order (after the caller's reversal) |
|---|---|---|
| three references corrected, work list kept | `DownloadLow/low.txt`, `DownloadMid/mid.txt` | `mid.txt`, `low.txt` - **dependent before its dependency** |
| post-order walk (below) | `DownloadMid/mid.txt`, `DownloadLow/low.txt` | `low.txt`, `mid.txt` - correct |

The verified replacement, which also drops the double-visit the work list allows:

```csharp
internal ServerFileInfos GetFileNames(Schema.Library library, string environment)
{
    Schema.Libraries order = new Schema.Libraries();
    CollectRequiredLibraries(library, order);

    ServerFileInfos fileInfos = new ServerFileInfos();
    // Walked backwards: CollectRequiredLibraries emits a library after everything it requires, so this is the
    // root first and each library ahead of its requisites - which is the order RemoteServerProcess.GetFileNames
    // reverses to load dependencies before the things that need them.
    for (int index = order.Count - 1; index >= 0; index--)
    {
        Schema.Library localLibrary = order[index];
        foreach (Schema.FileReference reference in localLibrary.Files)
            // ... unchanged body, reading localLibrary rather than library ...
    }

    return fileInfos;
}

private void CollectRequiredLibraries(Schema.Library library, Schema.Libraries order)
{
    if (order.Contains(library.Name))
        return;
    foreach (Schema.LibraryReference reference in library.Libraries)
        CollectRequiredLibraries(Catalog.Libraries[reference.Name], order);
    order.Add(library);
}
```

Recursion is safe here: `LibraryUtility.CheckCircularLibraryReference` refuses a circular requisite when one is added, and a library graph is tens of entries (35 library folders in the layout today).

## What not to change

- **De-duplication by file name alone, across libraries, is right** - `ServerFileInfos.Contains` matches on `FileName`, and the client's cache is flat: `LocalServer.GetLocalFileName` puts every assembly in `LocalBin\<server name>\<file name>` and every non-assembly beside the client program, and `LocalServer._filesCached` is keyed by file name too. Two libraries declaring a file of the same name cannot both reach that cache, so one entry is the honest answer.
- **The reversal in `RemoteServerProcess.GetFileNames`** stays as it is. It is the only caller.
- **`GetLibraryFilesNode`** (`libraries/Frontend/Source/Operators/Operators.cs`, around line 450) is the *other* implementation of the same question - the one behind the `Frontend.GetLibraryFiles` operator that `Frontend.Client/Session.cs` uses to pre-fetch an application's files - and it already recurses correctly. It is the evidence for what the intended behaviour is; leave its logic alone.

## Behaviour an administrator can notice

A required library that declares a file which is not on disk starts failing the call where today it is silently skipped: `FileUtility.IsAssembly` (`src/engine/Base.Windows/PathUtility.cs`, line 42) catches `FileLoadException` and `BadImageFormatException` and not `FileNotFoundException`, so `AssemblyName.GetAssemblyName` on a missing path propagates. That is the correct behaviour - a client cannot be sent a file the server has not got - but it is a change, and it is why this needs a migration-notes entry.

Nothing shipped in this repository reaches the fault today: no shipped library marks any of its files for a client environment, their assemblies all being server-side. `LibraryLoadingProbe` is the one exception and its file belongs to the root library in every scenario it is used in. The defect is older than the modernization.

## TODO

- Replace the work list in `Server.GetFileNames` with `CollectRequiredLibraries` as above, reading `localLibrary` for the file references, the full file name and the reported library name. Leave `RemoteServerProcess.GetFileNames` untouched. Preserve the file's tabs, CRLF line endings and byte-order-mark state.
- Add a fixture for this, `tests/DAE.Server.Tests/ClientFileNamesTest.cs` over `InProcessTestFixture` with `Libraries => new[] { "LibraryLoadingProbe" }` and no `LibrariesToRegister`, with two arms: the required library's file is in the answer (the reproduction above), and the diamond order (the three D4-created libraries above, asserting the reversed answer puts `low.txt` before `mid.txt`). Say in the fixture's remarks why it reaches an `internal` method by reflection. Keep it out of `LibraryLoadingTest`, whose subject is the assembly resolver rather than which files the server names for a client.
  - For the diamond arm each file has to exist on disk or `FileUtility.IsAssembly` throws. Declare the files with inserts into `System.LibraryFiles` (which creates the library) and `System.LibraryFileEnvironments`, then write a line of text into `Path.Combine(Instance.Directory, TestServerInstance.LibrariesFolderName, <library>, <file>)`; a text file reads back as `IsDotNetAssembly` false, which is what it is.
- Correct the sentence in `docs/architecture/libraries-and-class-loading.md` that says a class-loader miss "downloads the library's files from the server" - it is the library's files *and those of the libraries it requires*. That page measured 1,482 words against the 1,500-word limit on 2026-12-08, so the correction has about 18 words of headroom; run `python tools/docs-size-check/check_size.py`.
- Add the migration-notes entry to `docs/migration-notes/catalog-and-libraries.md` (3,253 words of 4,000 on 2026-12-08), which owns library assemblies and `.d4l` descriptors: a client fetching a class's files now also receives the files of the libraries that library requires, and a required library declaring a file that is not on disk fails the request instead of being skipped. `Look for` wants the literal strings a library descriptor would contain - `files.filereference`, `environments.string`, `WindowsClient` - and `GetFileNames` for an extension that calls it. Run `python tools/docs-migration-notes/check_notes.py`.
- Add a one-line `NOTE:` tripwire at `GetLibraryFilesNode.PopulateRequiredFiles` saying it keeps no record of the libraries it has already walked, so a wide requisite graph re-walks shared libraries (the result is still correct, the table de-duplicating by key); if a deployment's library graph ever makes that slow, give it a visited set as `Server.GetFileNames` has.
- Build (`dotnet build Dataphor.slnx`) and run the targeted tests: `dotnet test tests/DAE.Server.Tests --filter "FullyQualifiedName~ClientFileNamesTest|FullyQualifiedName~LibraryLoadingTest" --logger "console;verbosity=normal"`. Name the filter in the handoff.
