description: Make the two client libraries and the script-runner tool build and run without any Windows user-interface dependency, so that a plain console or service application can use them, and give the Windows applications a small registration point for the one feature that does need the server's network hosting code.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/DAE.Client/DAE.Client.csproj, src/client/DAE.Client/Design/, src/client/DAE.Client/ServerConnection.cs, src/client/DAE.Client/TerminalServices.cs, src/client/DAE.Client/View-263.cs, src/client/DAE.Client/DAEDataSet.cs, src/client/DAE.Client/ClientException.cs, src/client/DAE.Client/ClientException.resx, src/client/DAE.Client.Provider/DAE.Client.Provider.csproj, src/client/DAE.Client.Provider/Design/DAEParamterCollectionEditor.cs, src/hosts/D4Runner/D4Runner.csproj, src/engine/Server/Server.csproj, src/engine/Server.Hosting/DataphorServiceHost.cs, src/windows/DAE.Client.Controls/Design/, Dataphor.slnx, tools/layout/Layout.csproj, docs/migration-notes.md, docs/reference/compiler-defines.md, docs/modernization-plan.md
difficulty: medium
----
# Separate the client libraries from Windows Forms

First work item of WS6. `src/client/DAE.Client` (the data-access client: sessions, aliases, data sets, data views) and `src/client/DAE.Client.Provider` (the ADO.NET provider over it) are the layer every Dataphor client sits on, and both still carry Windows Forms and Visual Studio design-time code. Because of that, every project that uses them — the provider, the script runner `D4Runner`, and any future test of the client — needs a Windows user-interface target it has no use for. This item makes both libraries, and `D4Runner`, plain `net10.0` projects in `Dataphor.slnx`, and it does the one other thing that blocks putting them in the solution at all: it breaks `DAE.Client`'s project reference to the server's network-hosting assembly.

Nothing here changes what a client does. The visible result is three more projects in the solution build, a smaller dependency surface for anyone embedding the client, and one new registration call that the Windows applications make for themselves in later items.

## What is in the way, measured

Measured 2026-11-28 by reading the tree; the counts below are the work.

**Design-time code.** Outside `Design/`, `DAE.Client` touches Windows Forms and `System.Drawing` in exactly three places: three `[ToolboxBitmap]` attributes (`DataSet.cs`, `Session.cs`, `View.cs`), `TerminalServices.cs`, and some unused `using` directives. Everything else is in `Design/`, and each of its four files has its own answer:

| File | What it holds | Answer |
|---|---|---|
| `Design/Editor.cs` | `EditorDocumentTypeAttribute`, `ColumnNameEditor`, `SessionEditor` | split three ways, below |
| `Design/MemberLastDesigner.cs` | `PropertyLastSerializer : CodeDomSerializer` | delete |
| `Design/Serializer.cs` | `ActiveLastSerializer : PropertyLastSerializer` | delete |
| `Design/SessionSerializer.cs` | an older, *uncompiled* `internal ActiveLastSerializer : CodeDomSerializer` | delete |

- `EditorDocumentTypeAttribute` is **not** design-time-only: `src/windows/Dataphoria/Services/PropertyTextEditor.cs` reads it at run time to pick the editor language for a property, and 28 properties across `DAE.Client`, `Frontend.Client`, `Frontend.Client.Windows` and `DAE.Client.Controls` carry it. It is a plain `Attribute` with no user-interface dependency, so it stays in `DAE.Client`, in a file of its own.
- `ColumnNameEditor` **cannot be deleted**: it is named with `typeof(…)` by eleven properties in `DAE.Client.Controls`, one in `Frontend.Client.Windows`, and is the base class of `DAE.Client.Controls.Design.GridColumnNameEditor`. It moves to `src/windows/DAE.Client.Controls/Design/`, keeping its namespace `Alphora.Dataphor.DAE.Client.Design` so that only its assembly changes, not its type name. No reference to it anywhere is by string, so nothing in the tree breaks.
- `SessionEditor` and the two `CodeDomSerializer` subclasses exist only for the Visual Studio form designer, which cannot work with these components any more (plan WS6, layering row). They go, with the attributes that name them: the string-form `[Editor("…SessionEditor,…")]` on `DAEDataSet.cs:128` and `[DesignerSerializer("…ActiveLastSerializer,…")]` on `Session.cs:99` and `View.cs:38`, and in the provider the `typeof`-form `[Editor(typeof(DAEParameterCollectionEditor), …)]` on `Command.cs:170` and `[DesignerSerializer(typeof(ActiveLastSerializer), typeof(CodeDomSerializer))]` on `Connection.cs:21`, with `Design/DAEParamterCollectionEditor.cs` itself.

Verified on a scratch `net10.0` project (2026-11-28): the *string* forms of `[DesignerSerializer]`, `[Designer]` and `[Editor]`, and `[DesignerSerializationVisibility]`, all compile with no package reference. So every attribute that survives as a string stays exactly as written; only the `typeof` forms and the editor and serializer classes themselves have to go.

**`TerminalServices.cs`.** `TerminalServiceUtility.InTerminalSession` reads `System.Windows.Forms.SystemInformation.TerminalServerSession` — the single reason the file needs Windows Forms. `SystemInformation` implements that property with `GetSystemMetrics(SM_REMOTESESSION)`, so the replacement is a `user32.dll` declaration beside the two `wtsapi32.dll` ones the file already has, guarded by `OperatingSystem.IsWindows()` so that a non-Windows host gets the same fall-back the property already uses (`Environment.MachineName`). `ServerConnection` is the one caller, for the client name a remote session reports to the server.

**The hosting reference.** `ServerConnection` builds a `DataphorServiceHost` (assembly `Alphora.Dataphor.DAE.Server.Hosting`) for an in-process alias that is *not* embedded — the Windows client or the IDE hosting a full server with network endpoints inside its own process. The client's alias editor exposes it as an "Embedded" check box (`src/windows/Frontend.Client.Windows/Forms/EditAliasForm.cs`), so it is a live feature and a configuration shape already on disk. It is also, measured, the **default** one: `InProcessAlias.IsEmbedded` is a plain `bool` field that defaults to false, and `src/windows/Dataphoria/Dataphoria.cs:320` creates exactly such an alias when a machine has no alias configuration yet — so this is the path the IDE takes on first run, not an exotic corner. Treat the error path below as reachable, and the registration in the two later items as required rather than optional. That project reference is why these projects cannot simply join the solution: `protocol-corewcf-host` measured that a project receiving `CoreWCF.NetTcp` *through a project reference* reports the package-audit warning `NU1902`, which `AGENTS.md` forbids suppressing, and that only a direct package reference plus `<FrameworkReference Include="Microsoft.AspNetCore.App" />` clears it. Carrying that pair into `DAE.Client`, the provider, `D4Runner`, `Frontend.Client` and both Windows applications — seven projects, for a feature two of them use — is what this item replaces with a seam.

## The seam

Declared in the **server** assembly, in `src/engine/Server/Server/`, namespace `Alphora.Dataphor.DAE.Service` (where `DataphorServiceHost` already lives, so `ServerConnection` keeps its `using` line unchanged):

```csharp
/// <summary>A full server with network endpoints, hosted in this process: what a non-embedded in-process alias starts.</summary>
public interface IDataphorServiceHost
{
    string InstanceName { get; set; }
    IServer Server { get; }
    void Start();
    void Stop();
}

/// <summary>Builds the host a non-embedded in-process alias starts. Install before connecting through such an alias.</summary>
public static class DataphorServiceHostFactory
{
    public static Func<IDataphorServiceHost> BuildCall;
}
```

`DataphorServiceHost` implements the interface — it already has all four members with these signatures, so this should be a declaration change only. `ServerConnection` holds its field as `IDataphorServiceHost` and calls `DataphorServiceHostFactory.BuildCall`; with no call installed it raises a new `ClientException` code (121137, the next free one) whose message names what to do: *reference `Alphora.Dataphor.DAE.Server.Hosting` and install `DataphorServiceHostFactory.BuildCall`, or mark the alias embedded*. Installing it is one line and needs no adapter class:

```csharp
DataphorServiceHostFactory.BuildCall = () => new DataphorServiceHost();
```

**Nothing installs it when this item lands**, because neither Windows application is converted yet, so between this item and the two that follow a non-embedded in-process alias raises that error. Nothing runs either application today, so nothing observes it. `ui-windows-client-port` installs the call in the Windows client's start-up and `ui-dataphoria-port` in Dataphoria's; both tickets carry that as a task, and both add the direct `CoreWCF.NetTcp` package reference and the ASP.NET Core framework reference the audit measurement requires.

The alternative is `CentralPackageTransitivePinningEnabled` in `Directory.Packages.props`, pinning `Microsoft.AspNetCore.WebUtilities` (plan, *What this hands on*, and that file's own comment). It is rejected here: it is `security-dependency-audit`'s call to make for the whole repository, it is not on the board, and it would leave the provider and the script runner dragging a WCF host into their dependency closure, which is the layering this item exists to fix.

## What this does not fix

`DAE.Client` still references `src/engine/Server/Server.csproj`, for the *embedded* in-process alias (`new Server.Server()`), `InstanceManager` and `ServerConfiguration`. That project carries `CoreWCF.Primitives` and `<FrameworkReference Include="Microsoft.AspNetCore.App" />` (added by `host-generic-host`), so every user of `DAE.Client` — the ADO.NET provider included — still needs the ASP.NET Core shared runtime at run time, which every .NET SDK and ASP.NET Core runtime install provides. Shedding that would mean a second seam for the embedded alias, moving `ServerConnection`'s embedded branch out of the client, and it is not this item's scope. Leave a `NOTE:` at the seam saying so, with its revisit condition (a client deployment that cannot carry the ASP.NET Core shared runtime), and say it in the handoff so that WS9's ClickOnce item knows the client's run-time prerequisite.

## Dead files deleted on the way

- `src/client/DAE.Client/View-263.cs`, 5,560 lines, is a pre-rename copy of `View.cs` plus parts of `DataSet.cs`: nothing compiles it, it declares a second `DataView`, `DataField`, `StopProcessHandler` and `ActiveLastSerializer`, and it uses the old `L`-prefixed local naming. It is the same kind of file `device-connection-cleanup` deleted from the Connection library. Delete it. It holds the only sites of the compiler define `DATAVIEWBOOKMARKS`, so that row leaves `docs/reference/compiler-defines.md`.
- The dead `#if USEASYNCSTOPPROCESS` branch in `DAEDataSet.cs:276` and the `StopProcessHandler` delegate it is the only user of. Nothing defines the symbol, and the branch calls `Delegate.BeginInvoke`, which cannot work on modern .NET: it is the fourth and last site of known defect K5. Deleting it removes that define's last site too, so its row leaves the compiler-defines page as well.
- `src/client/DAE.Client/Design/SessionSerializer.cs`, as above: uncompiled, and would collide with `Serializer.cs` if a glob ever picked it up.

## Edge cases & interactions

- **Resource manifest names are load-bearing.** `Strings.Get` and `ClientException` look resources up by the hard-coded base names `Alphora.Dataphor.DAE.Client.Strings` and `Alphora.Dataphor.DAE.Client.ClientException`; the provider does the same for its two. `Directory.Build.props` sets `EmbeddedResourceUseDependentUponConvention=false` for exactly this reason, but verify rather than assume: raise one `ClientException` and one `ProviderException` after the conversion and check the message is the resource text and not a missing-resource placeholder. The new code 121137 needs its message added to `ClientException.resx`.
- **Removing the toolbox bitmaps changes each assembly's manifest.** `DAE.Client` embeds `Icons/DataSession.bmp`, `DataSource.bmp` and `DataView.bmp`, and the provider `Icons/DAECommand.bmp`, `DAEConnection.bmp` and `DAEDataAdapter.bmp`, each named only by the `[ToolboxBitmap]` attribute being deleted. Delete the files with the attributes and say so in the migration notes: a custom extension cannot have read them by name, but the manifest is observable.
- **`Properties/AssemblyInfo.cs` must keep only what the SDK does not generate**, or the build fails with `CS0579`; `Directory.Build.props` lists what that is. Check whether either project carries a `DAERegister` attribute before trimming — the library loader reads it.
- **`EnableDefaultItems=false` is repository-wide**, so an SDK conversion will not silently start compiling a file the legacy project left out. Keep the explicit `Compile` and `EmbeddedResource` lists, as every converted project here does, and drop the two `app.config` files (`host-generic-host` dropped the hosts').
- **`D4Runner`** is one 154-line file but references `DAE.Client`; it is the project whose `NU1201` error the plan tracks, and it should build clean once `DAE.Client` is `net10.0`.
- **The runtime layout.** Add `DAE.Client`, `DAE.Client.Provider` and `D4Runner` to the `Bin` list of `tools/layout/Layout.csproj`. All three are `net10.0`, so the `NOTE:` in that file about a `net10.0-windows` project joining the list does not bite yet — `ui-controls-port` is the first that will.
- **`Frontend.Client` is untouched** and keeps its references to both `DAE.Client` and `DAE.Client.Controls`; it stays unconverted until `ui-frontend-client-port`. Moving `ColumnNameEditor` into `DAE.Client.Controls` must keep `Frontend.Client.Windows`'s single `typeof` reference compiling — that project already references `DAE.Client.Controls`, so check rather than assume, through the spike if that is the only way to compile it at this point.
- **Two engines in one process.** Nothing here changes it, but the embedded alias is how a client ends up with a catalog cache beside an in-process server; `bug-object-id-counter-is-process-wide` and `bug-client-catalog-rebuild-reuses-object-ids` settled that interaction and the seam must not disturb it. The new tests use a stub host, not a real one, so they do not re-enter it.
- **A process-wide static set from application start-up** is what `BuildCall` is, like `DataphorServiceHostHooks`: a test that replaces it must restore it in a teardown, or it leaks into every later fixture in the run.
- **Signing and versioning** come from `Directory.Build.props`; drop the legacy `SIGNASSEMBLIES` constant and the `DocumentationFile` lines, as the converted projects did.

## Tests

In `tests/DAE.Server.Tests` — it is `net10.0`, and once `DAE.Client` is too it can reference the client directly, which is the first return on this layering:

- **The alias branch chooses the host, and says so when it cannot.** Install a stub `IDataphorServiceHost` through `DataphorServiceHostFactory.BuildCall`, construct a `ServerConnection` over an `InProcessAlias` with `IsEmbedded` false, and assert the stub was built with the alias's instance name, that `autoStart` reached its `Start`, that `ServerConnection.Server` is the stub's server, and that disposing the connection stopped it. Then clear the call and assert `ClientException` code 121137. This is the one piece of branching logic the item adds and the contract the two later tickets register against.
- **The terminal-session fall-back.** One case: off a terminal session `InTerminalSession` is false and `ClientName` is `Environment.MachineName`.

Nothing else: the project conversions are what the build checks, the attribute deletions are what the compiler checks, and the deleted files are compiled by nothing.

## TODO

- Read the plan's WS6 section and re-measure anything in this ticket you are about to rely on.
- Add `IDataphorServiceHost` and `DataphorServiceHostFactory` to `src/engine/Server/Server/`; make `DataphorServiceHost` implement the interface; point `ServerConnection` at the factory; add `ClientException.Codes` 121137 with its `.resx` message.
- Split `DAE.Client/Design/`: keep `EditorDocumentTypeAttribute` in its own file, move `ColumnNameEditor` to `src/windows/DAE.Client.Controls/Design/` with its namespace intact, delete the rest of the folder and the attributes that name the deleted types.
- Delete the three `[ToolboxBitmap]` attributes and three icon resources in `DAE.Client`, and the three and three in `DAE.Client.Provider` with `Design/DAEParamterCollectionEditor.cs` and the two attributes that name it.
- Replace `SystemInformation.TerminalServerSession` in `TerminalServices.cs` with a guarded `GetSystemMetrics(SM_REMOTESESSION)`; remove the now-unused `System.Drawing` and `System.Windows.Forms` using directives across both projects.
- Delete `View-263.cs`, `Design/SessionSerializer.cs` and the dead `#if USEASYNCSTOPPROCESS` branch with its delegate; update the two rows in `docs/reference/compiler-defines.md`.
- Convert `DAE.Client.csproj`, `DAE.Client.Provider.csproj` and `D4Runner.csproj` to SDK-style `net10.0` with explicit item lists; add all three to `Dataphor.slnx` and to the `Bin` list of `tools/layout/Layout.csproj`; drop the `app.config` files.
- `dotnet build Dataphor.slnx` clean in Debug and Release, and `dotnet restore Dataphor.slnx` with no `NU1902` or other audit warning — report the restore result, because it is the reason the seam exists.
- Write the two test cases above; run them plus the existing fixtures covering what you touched: the new fixture by name, `ServiceUtilityTest`, `HostBindingHookTest`, `CoreWcfProtocolTest`, `InstanceManagerTest`, `OutOfProcessProtocolTest`. Name the filters in the handoff.
- `docs/migration-notes.md`: the registration call a non-embedded in-process alias now needs; `ColumnNameEditor`'s move to the controls assembly; the deleted design-time types and toolbox bitmaps; the three projects' new target framework.
- Mark `ui-client-layering` **Done** in the plan's WS6 work-item table with what landed, and add the one-line correction that the embedded alias keeps `DAE.Client` on the ASP.NET Core framework reference.
- Leave the `NOTE:` tripwire at the seam about the remaining `Server` reference, and say in the review handoff what is still inert (nothing installs `BuildCall` yet) and which later ticket installs it.
