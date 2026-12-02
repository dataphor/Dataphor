description: Delete fifteen files that sit in the source tree but take no part in the build, so that what is on disk is what gets compiled, and correct the two places that still describe one of them as a working interface.
architecture: docs/modernization-plan.md#ws1-build-and-workspace
files: src/engine/DAE/Runtime/DataVar.cs, src/engine/DAE/Runtime.Data/Index.cs, src/engine/DAE/Runtime.Data/Scan.cs, src/engine/DAE/Runtime.Data/TableBuffer.cs, src/engine/DAE/Runtime.Data/TestValues.cs, src/engine/DAE/Runtime.Data/UnimplementedTableValues.cs, src/engine/DAE/Runtime.Instructions/GeneratorNodes.cs, src/engine/DAE/Runtime.Instructions/TestNodes.cs, src/client/DAE.Client.Provider/Exception.cs, src/windows/DAE.Client.Controls/SpeedButton.cs, src/windows/DAE.Client.Controls/Design/GridColumnCollectionEditor.cs, src/windows/DAE.Client.Controls/Design/GridColumnsSerializer.cs, src/protocol/Client/Server/ServerFactory.cs, src/protocol/Client/Client.csproj, libraries/Frontend/Source/app.config, libraries/Frontend/Source/EveryNode.dil, src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj, docs/reference/call-level-interface.md, src/engine/DAE/Server/Engine.cs, docs/modernization-plan.md, AGENTS.md
difficulty: medium
----
## What this is

The first half of `build-globbing-cleanup`, split out because it is the half with judgement in it. Every project in this repository lists its source files explicitly — `Directory.Build.props` sets `EnableDefaultItems=false` for the whole tree — which means a `.cs` file can sit beside a project that never compiles it, and twelve do. Those twelve, plus three non-source strays, are deleted here. The sibling ticket `build-globbing-cleanup` then turns on the compiler's own "compile what is beside me" behaviour, which is only safe once the files that nothing compiles are gone.

Deleting first and globbing second is not a preference, it is the ordering the files force. Four of the twelve would break the build the moment a glob picked them up: `GeneratorNodes.cs` imports a .NET Remoting namespace that does not exist on .NET 10, and `SpeedButton.cs`, `Design/GridColumnCollectionEditor.cs` and `Design/GridColumnsSerializer.cs` each re-declare a type that a compiled file in the same project already declares, which is an immediate `CS0101`.

## What is dead, and why each one is

Measured 2026-12-01 by comparing every `.cs` file under each project directory with that project's `<Compile Include=...>` paths, across all 48 project files outside `legacy/`. Three projects have strays; the other 45 match their folders exactly. The count agrees with the figure in AGENTS.md under *A file on disk is not necessarily compiled*.

**Eight in `src/engine/DAE`, which `DAE.csproj` does not compile** (246 `.cs` files on disk, 238 listed):

- `Runtime/DataVar.cs`
- `Runtime.Data/Index.cs`
- `Runtime.Data/Scan.cs`
- `Runtime.Data/TableBuffer.cs`
- `Runtime.Data/TestValues.cs`
- `Runtime.Data/UnimplementedTableValues.cs`
- `Runtime.Instructions/GeneratorNodes.cs`
- `Runtime.Instructions/TestNodes.cs`

Each is mentioned outside itself only by the other seven, so the set is self-contained and goes as one. Note that `src/engine/DAE/Runtime.Data/` keeps compiled files named `IndexException`/`ScanException` in its resource tables, and `tests/libraries/TestFramework.Coverage.Base/Source/TestNodes.cs` is a *different, compiled* file with the same base name — do not touch either.

**One in `src/client/DAE.Client.Provider`** (8 on disk, 7 listed): `Exception.cs`, declaring `DAEProviderException`. Nothing anywhere in the tree names that type, including the file's own project.

**Three in `src/windows/DAE.Client.Controls`** (45 on disk, 42 listed), all duplicate declarations:

- `SpeedButton.cs` — `class SpeedButton` is also declared at `BitmapButton.cs:101`, which *is* compiled, and that is the one the six callers in this project resolve to. The stray is an older copy.
- `Design/GridColumnCollectionEditor.cs` — its type is also declared in the compiled `Design/Editor.cs`.
- `Design/GridColumnsSerializer.cs` — its type is also declared in the compiled `Design/Serializer.cs`.

`DAE.Client.Controls.csproj` carries a comment naming this work for the last two; it needs to name the third as well, or go with them.

**One listed but inert:** `src/protocol/Client/Server/ServerFactory.cs`. `Client.csproj:50` does list it, but every line after the licence header sits inside one `/* … */` block, so it contributes nothing to the assembly. Delete the file *and* its `<Compile>` entry.

**Two non-source strays in `libraries/Frontend/Source`:** `app.config`, which names the old .NET Framework version and which no item in any project picks up, and `EveryNode.dil`, a form-document fragment nothing in the tree references. `library-frontend-web-leftovers` left both deliberately, saying this item owns them.

## No migration note is owed, and that needs stating rather than assuming

The rule is that a change a custom C# extension could notice — a public type or member included — earns an entry under `docs/migration-notes/`. Twelve of these files declare public types, so the question is real. It resolves the other way for every one of them: a file in no compile list was never in any built assembly, so no application or extension could ever have bound to the type. That is the same reasoning `library-frontend-web-leftovers` and `hygiene-remove-dead-compiled-files` recorded for their own sets.

`ServerFactory` needs its own line of evidence because it is the one file a project *lists*. Its body was commented out in September 2009 (`7419c8c5`, "Added ClientXXX implementations to provide IRemoteXXX for the LocalXXX objects to consume") — before the 3.1 release — so no shipped 3.x assembly contained it either. Confirm this with `git log --follow` on the file before deleting, and say so in the handoff.

## The two stale descriptions to correct

`ServerFactory` has not existed in a built assembly since 2009, but two places still describe it as live. Both are corrected here, because this is the change that removes the file they point at.

**`docs/reference/call-level-interface.md:22`** tells a reader that a caller wanting a server over the network asks `Alphora.Dataphor.DAE.Server.ServerFactory.Connect` for an `IServer`, and names the file. That is wrong and has been for a long time. The live path is `ServerConnection` in `src/client/DAE.Client/ServerConnection.cs`, which builds a `ClientServer` and wraps it in a `LocalServer` (`src/protocol/Client/Server/LocalServer.cs`); `tests/DAE.Server.Tests/ProtocolClient.cs` and `tests/TestHarness/Program.cs` are worked examples. Rewrite the sentence to describe that, keeping the paragraph's actual point — that the same interfaces serve an in-process server and a remote one, so the calling code is the same either way. Keep the sentence about the in-process caller and `src/hosts/Host`, which is still correct.

**`src/engine/DAE/Server/Engine.cs:78`** carries `<see cref="ServerFactory"/>` in a documentation comment, pointing at a type that is not in any assembly. Reword that one sentence to name the live route. XML documentation generation is off for this repository, so nothing warns about it today; it is corrected because it misleads a reader, not because the build complains.

## Two records that describe the state this ticket ends

- `AGENTS.md`, under *Rules that are easy to break*, the bullet **A file on disk is not necessarily compiled**, states that 12 such files exist and lists them by folder. After this ticket the count is zero but the *rule* still holds, because `EnableDefaultItems=false` is still set — the sibling ticket is the one that retires the rule. Reduce the bullet to the rule and the property, and drop the inventory; do not delete the bullet.
- `docs/modernization-plan.md:197` names `src/engine/DAE/Runtime.Instructions/TestNodes.cs` as an uncompiled file holding stale run-time library paths, to be deleted by this work. Mark that bullet done.

Leave the WS1 work-item row for `build-globbing-cleanup` (`docs/modernization-plan.md:244`) to the sibling ticket, which finishes the item.

## Edge cases & interactions

- **A deleted type that a D4 class name publishes.** `DAERegister.GetClasses()` registers subclasses of a handful of base types under D4 class names, and a D4 class name is a compatibility surface: a library or form document can contain one as a string. `hygiene-remove-dead-compiled-files` had to reason about exactly this for `TableForEachNode`. It cannot bite here — registration walks types in a *built assembly*, and none of these files is in one — but check it rather than assume it: for each file, confirm the type derives from none of the five registered base types, or that it does and was still never built. Verified by inspection; no test.
- **A base-name collision with a compiled file.** `TestNodes.cs` and `TestValues.cs` exist more than once in the tree under the same base name, one copy compiled and one not (AGENTS.md has a standing warning about same-named files in `src/engine/DAE` and `src/engine/Server`). Delete by full path, never by name, and never through a recursive match. Verified by the build.
- **`SpeedButton`'s six callers.** `DBDateLookup.cs`, `DBGrid.cs`, `DBNumericScrollBox.cs` (twice), `IncrementalSearch.cs` and `LookupBase.cs` all construct or call `SpeedButton`, and `DBGrid.cs:4777` names it as a *string* in `DefaultControlClassName`. All of that must keep resolving to the declaration in `BitmapButton.cs`. Verified by building `DAE.Client.Controls` and by the UI tests that construct these controls.
- **`libraries/Frontend/Source/app.config` and the SDK's app-config detection.** The SDK finds an `app.config` through `None`/`Content` items, which `EnableDefaultItems=false` suppresses, so the file is inert today. Confirm the Frontend server library's build output is unchanged — in particular that no `Frontend.Server.dll.config` appears or disappears in the runtime layout. Verified by inspecting the layout after a build.
- **The coverage area map.** `hygiene-remove-dead-compiled-files` and `hygiene-remove-rest-leftovers` each had to drop an exclusion from the coverage tool's `areas.json` when they deleted files, and review added `ShippedMapTest` so that a path left behind by a deletion fails instead of silently matching nothing. Check whether any of the fifteen paths appears in that map; if one does, drop the entry in this change and run that test.
- **`docs/` link and size gates.** Editing `docs/reference/call-level-interface.md` can break an anchor another page links to. Run the link checker named in `.github/workflows/docs.yml`; the file is not in a word-capped set, so the size checker is not implicated.

## Tests

No new test. Every item here is a deletion of something no assembly contains, and the thing that proves it is the build plus the existing suite — a test asserting that a type is absent would pin the deletion rather than any behaviour. The one behaviour at risk, `SpeedButton` resolving to the compiled declaration, is already covered by the UI tests that construct these controls.

## TODO

- Re-run the audit before deleting anything, and keep its output for the handoff: for each of the 48 project files outside `legacy/`, compare the `.cs` files under its directory with its `<Compile Include=...>` paths. Expect exactly the twelve files listed above, in exactly three projects.
- For each of the twelve, confirm the only mention outside the file itself is in its own project file or in one of the other eleven, and that it is not a subclass of a `DAERegister.GetClasses()` base type in a built assembly. Record the result per file.
- Confirm with `git log --follow` that `src/protocol/Client/Server/ServerFactory.cs` was commented out before 3.1 shipped.
- Delete the twelve `.cs` files, plus `src/protocol/Client/Server/ServerFactory.cs` and its `<Compile>` entry in `src/protocol/Client/Client.csproj`, plus `libraries/Frontend/Source/app.config` and `libraries/Frontend/Source/EveryNode.dil`.
- Remove or adjust the comment in `src/windows/DAE.Client.Controls/DAE.Client.Controls.csproj` that names the two `Design/` strays, so that it does not outlive them; if it is kept for `SpeedButton.cs`, name that file too.
- Rewrite the remote-connection sentence in `docs/reference/call-level-interface.md` to name `ServerConnection`, `ClientServer` and `LocalServer`, and reword the `<see cref="ServerFactory"/>` sentence in `src/engine/DAE/Server/Engine.cs`.
- Reduce the **A file on disk is not necessarily compiled** bullet in `AGENTS.md` to the rule and the property, dropping the file inventory; mark the `TestNodes.cs` bullet at `docs/modernization-plan.md:197` done.
- Check `areas.json` in the coverage tool for any of the fifteen paths; drop the entry and run `ShippedMapTest` if one is there.
- Preserve each edited file's line endings, indentation and byte-order-mark state. No migration-notes entry — state the reason in the handoff.
- Build (`dotnet build Dataphor.slnx`), then run the targeted tests: the `DAE.Client.Controls` and client-provider coverage in `tests/UI.Tests` (`ControlConstructionTest`, `ControlResourceTest`, `HardCodedResourceNameTest`), `tests/DAE.Server.Tests` filtered to the engine runtime-data and instruction areas, and `ShippedMapTest` if the coverage map changed. Name the filters used in the handoff.
- Run the documentation link checker from `.github/workflows/docs.yml`.
