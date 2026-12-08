description: When a desktop client has to fetch program files from the server to use a feature, it only fetches the files belonging to the one library that feature lives in, and silently misses the files of the other libraries that one depends on.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/engine/Server/Server/Server.cs, src/protocol/Client/Server/LocalServer.cs, tests/libraries/LibraryLoadingProbe/LibraryLoadingProbe.d4l
repro: static
severity: wrong-result
likelihood: contrived
tradeoffs: Nothing shipped in this repository can reach the fault today, because no shipped library marks any of its files for the client, so a maintainer may reasonably leave it until something needs it; and a reproduction needs a second test library with a registered class of its own, which is new test scaffolding rather than a new case in an existing fixture.
----
# The server's answer to "which files does this class need" only ever looks at one library

Found by reading, during the review of `ui-windows-client-runs`, which was the first pass to make the client's file-download path run at all.

## What happens

A desktop client can hold a small engine of its own. When something in that engine names a class it has not got - a device, a connection class, a custom node - the client asks the server for the files it needs, downloads them into a cache folder beside the client, and loads them. The server answers that question in `Server.GetFileNames` (`src/engine/Server/Server/Server.cs`, around line 903). The client side is `LocalServer.ClassLoaderMissed`.

The server is meant to answer with the files of the class's own library **and of every library that library requires** - its own comment in `RemoteServerProcess.GetFileNames` says exactly that: *"Build the list of all files required to load the assemblies in all libraries required by the library for the given class"*. It does walk the required libraries: it keeps a work list, takes the next library off it, and adds that library's own requirements to the list.

But inside that loop it reads the files of the library it was *called* with rather than the one it just took off the work list, three times over: the loop over file references, the full path it builds for each one, and the library name it reports back. So the walk visits every required library and collects the root library's files again each time, which the de-duplication check then throws away. A file belonging to a required library is never returned, so the client never downloads it.

## Why nobody has seen it

A file is only ever offered to a client if its entry in the library's `.d4l` names the client environment, and **no library shipped in this repository names any environment at all** - their assemblies are all server-side. The one exception is the test library `tests/libraries/LibraryLoadingProbe`, added for exactly this kind of exercise, and its one file belongs to the root library in every scenario it is used in. So the fault is real but currently unreachable by anything in the tree.

It is also not something the port introduced; the code has had this shape since before the modernization began.

## What would confirm it

A library with a registered class of its own, which requires a second library carrying a file marked for the client environment. Ask the server for that class's files and the second library's file will be missing from the answer. That needs a second test library with its own assembly and registration, which is why this is filed rather than fixed in place.

## What a fix has to respect

- The answer is ordered, and `RemoteServerProcess.GetFileNames` deliberately reverses it so that dependencies load before the things that need them. A fix that starts returning required libraries' files has to keep that order meaningful.
- The same work list is used both as a queue and as the set of libraries already seen, but entries are removed as they are taken off it, so a library required by two others is visited twice. Harmless while the loop collects nothing, worth tidying once it does.
- `File.GetLastWriteTimeUtc` and `FileUtility.IsAssembly` are called on each file as it is collected, so a required library that declares a file which is not on disk would start failing the call where today it is silently skipped. That is the correct behaviour, but it is a change in what an administrator sees.
