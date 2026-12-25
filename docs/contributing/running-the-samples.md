# Running the samples

How to put a Dataphor form on screen: build the tree, start a server out of process, register the sample libraries, and run the Windows client against them. Written for someone who has just cloned the repository and has never started this system.

Everything here is by hand, and this page is what a person follows; the companion record of what each pass saw is the [node type checklist](node-type-checklist.md). The only automated tests that open a window of a shipped program are the two smoke tests in `tests/UI.Tests`, which are an alarm rather than a substitute for this page: `WindowsClientSmokeTest` starts the client on one application, opens a derived browse form and saves a row through a derived edit form, `DataphoriaSmokeTest` starts the development environment, connects it to a server and runs one script, and neither asserts anything about how anything looks. The rest of `tests/UI.Tests` covers the pieces that can be asserted without a server and a screen.

## Before you start

You need what [Build and test](build-and-test.md) needs and nothing more: the .NET 10 SDK and Windows. No database server — every library this page covers uses a session table or the in-memory device.

Two rules shape the whole procedure, and skipping either dirties the repository or the machine:

- **A running server writes into its library directory.** It creates folders there and may rewrite `.d4l` files. So the server is never started against `artifacts/layout/`, always against a copy.
- **A server registers its instance in the machine's instance list** under `%ProgramData%\Alphora\Dataphor\4\`, and the client writes a downloaded help file into its own `bin\Help`. An environment variable keeps the instance list out of `%ProgramData%`; the help file is one more reason the run happens in a copy.

## The procedure

### 1. Build

```
dotnet build Dataphor.slnx
```

The build also assembles the runtime layout. Find it through MSBuild rather than spelling the path:

```
dotnet msbuild tools/layout/Layout.csproj -getProperty:DataphorLayoutDir
```

### 2. Copy the layout somewhere outside the repository

Copy the whole folder — `bin\` and `Libraries\` together. A short path keeps the later commands readable:

```
robocopy <layout> C:\DataphorRun /E
mkdir C:\DataphorRun\Instances
```

Everything from here runs out of `C:\DataphorRun\bin`.

### 3. Point the instance list at a temporary folder

Set `DATAPHOR_INSTANCE_DIRECTORY` **in every shell that starts the server or the client**. It names the folder that holds the instance list, the catalog, the library data and the logs, so the machine's own list under `%ProgramData%` is neither read nor written:

```
set DATAPHOR_INSTANCE_DIRECTORY=C:\DataphorRun\Instances
```

The variable does not change where the server reads libraries from. An instance the list does not already name is registered with a default configuration whose library directory is the layout's own `Libraries\` — which is why step 2 copied the layout: the copy's `Libraries\` is what gets written to.

### 4. Start the server

```
C:\DataphorRun\bin\DAEServer.exe -n SampleRun
```

It prints `Dataphor Server instance SampleRun started` and `The listener service is serving in this process`, and Ctrl+C stops it. Leave it running in its own window.

Two things to expect the first time:

- **Windows Defender Firewall asks whether to let `DAEServer.exe` communicate on private and public networks.** The run does not need an answer: the client, the script runner and the listener all reach the server over the loopback address, which the firewall does not filter. Dismiss the prompt with Cancel unless you mean to reach this server from another machine.
- The folder from step 2 gains `Instances\SampleRun\` with a SQLite catalog, a `LibraryData` folder per library, and a log.

### 5. Register the libraries and create the applications

`D4Runner.exe`, in the same `bin\`, runs D4 against a started server. It takes `/Instance:`, `/Host:` and `/Port:`, a script on the command line or `/File:<path>`, and connects as `Admin` with an empty password. A script on the command line must be a single line; use `/File:` for anything longer.

```
C:\DataphorRun\bin\D4Runner.exe /Instance:SampleRun "RegisterLibrary('Frontend'); RegisterLibrary('TestFramework.Controls');"
C:\DataphorRun\bin\D4Runner.exe /Instance:SampleRun "Frontend.ExecuteScript('TestFramework.Controls', 'SetupSampleComponents');"
C:\DataphorRun\bin\D4Runner.exe /Instance:SampleRun "Frontend.ExecuteScript('TestFramework.Controls', 'SetupSampleApplications');"
```

The first command has to come first, and `Frontend` has to be in it. A catalog built from nothing has no `Applications` table variable, because that table variable and every operator the second command uses belong to the `Frontend` library; a client pointed at a server without it fails at `Unknown identifier "Applications"`.

The second command runs [`SetupSampleComponents.d4`](../../tests/libraries/TestFramework.Controls/Documents/SetupSampleComponents.d4), which registers `Sample.Components`, creates the generators three of its forms need, runs the library's own `Sample02CreateApplication` script and adds one application per top-level form. The script lives in a test library rather than in the sample because `Sample.Components` ships no `Register` document, and a sample library is not edited to grow one.

The third command runs [`SetupSampleApplications.d4`](../../tests/libraries/TestFramework.Controls/Documents/SetupSampleApplications.d4), which does the same job for the three samples that have real data in them — `Sample.Rental`, `Sample.DetailAdd` and `Sample.Forms`. It is in the same test library for the same reason, and *What the data-shaped samples need* below says what it has to do that `SetupSampleComponents` did not. Leave it out if only `Sample.Components` is wanted; nothing in the second command depends on it.

Registering `TestFramework.Controls` also runs its own `Register` document, which adds three more applications — `ProbeControls`, `ProbeSchedule` and `ProbeScheduleWeek` — over the probe forms described in [the node type checklist](node-type-checklist.md). They need nothing else: each builds its own session tables.

Two further libraries are worth registering if you mean to exercise the script compiler or the client's library download:

```
C:\DataphorRun\bin\D4Runner.exe /Instance:SampleRun "RegisterLibrary('Sample.ScriptAction'); RegisterLibrary('LibraryLoadingProbe');"
C:\DataphorRun\bin\D4Runner.exe /Instance:SampleRun "insert row { System.Name('BCLAccess') Application_ID, System.Name('LibraryLoadingProbe') Library_Name } into ApplicationLibraries;"
```

`Sample.ScriptAction`'s own `Register` document adds the `BCLAccess` application, whose single button compiles a C# fragment at run time against assemblies outside the client's own reference closure. The second command adds `LibraryLoadingProbe` to that application's libraries, which is what makes the client download and load an assembly on connect — see *The client downloads an application's assemblies* below.

Every command in this step is once per instance: each registers libraries and inserts rows, so a second run fails on what the first one already did (`RegisterLibrary` first of all). If a run stops part way, start over from an empty instance rather than repeating a command — stop the server, delete `C:\DataphorRun\Instances\SampleRun`, and start again at step 4.

### 6. Create the alias

The client reaches a server through a named alias, and by default the alias list is per-machine and per-user state that lives outside the repository. There is no command-line way to *add* an alias; start the client with no arguments and it shows the connect form:

```
C:\DataphorRun\bin\WindowsClient.exe
```

Then: **Add...** → **Alias Name** `SampleRun` → on the **Connect** tab leave **Host** as `localhost` and pick or type `SampleRun` as the **Instance** (the dropdown lists what the listener on that host reports) → **Accept**. Back on the connect form, select the alias, leave **User ID** as `Admin` and the password empty, and **Accept**.

This writes two files, both outside the repository and both safe to delete afterwards:

| File | What is in it |
|---|---|
| `%APPDATA%\Alphora\Dataphor\4\Aliases.config` | The alias. No password: an empty one is the default and is not written. |
| `%ProgramData%\Alphora\Dataphor\4\Aliases.config` | An empty machine-wide alias list. Saving always writes both files; this one takes the aliases not marked "this user only", and there are none. |

The `4` in each path is the major version, so a 3.1 installation on the same machine is untouched.

This is the one step that needs a person at the keyboard. Once the alias exists it is reusable, so it is a once-per-machine cost.

**To keep the alias out of those two files, or to create it without the form**, set `DATAPHOR_ALIAS_DIRECTORY` to a folder of your own in every shell that starts the client. The client then reads and writes a single `Aliases.config` in that folder and neither of the paths above, exactly as `DATAPHOR_INSTANCE_DIRECTORY` does for the instance list — so the whole run, aliases included, can live in the scratch folder from step 2:

```
set DATAPHOR_ALIAS_DIRECTORY=C:\DataphorRun\Aliases
```

The alias still has to be created once, on the connect form as above or by a program: call the same API the form's Accept button calls — `AliasManager.LoadConfiguration`, add a `ConnectionAlias` with its `Name`, `InstanceName` and `HostName`, then `AliasManager.SaveConfiguration` — from a throwaway `net10.0` program that references `Alphora.Dataphor.DAE.Client.dll` out of the copy's `bin\`. This is the route the automated smoke test takes (`WindowsClientSmokeTest` in `tests/UI.Tests`), which is why the override exists.

### 7. Start a sample

```
C:\DataphorRun\bin\WindowsClient.exe -alias SampleRun -application Sample03
```

With both arguments the client goes straight to the application's start form, skipping the connect form and the application list. With `-alias` alone it asks which application.

The application IDs `SetupSampleComponents` creates are `Samples` (an index of every sample) and `Sample01`, `Sample02`, `Sample03`, `Sample04`, `Sample05`, `Sample06`, `Sample07`, `Sample08`, `Sample09`, `Sample10`, `Sample11STH` and `Sample11MTH`. `SetupSampleApplications` adds thirteen more:

| Application | What it opens |
|---|---|
| `Rental` | The rental application's main form, which opens six others |
| `RentalMovieActor` | A customization of a derived browse, with a filter built by a script |
| `RentalAddSale` | A sale, with its sale items as an embedded detail form |
| `RentalReturnVideo` | The rented-video browse with its Return Video action |
| `RentalMovie`, `RentalAccount`, `RentalAvailable` | Plain derived browses over a table, a table and a view |
| `DetailAdd` | A master browse with the customized detail form embedded in it |
| `DetailAddDetail` | That customized detail browse on its own |
| `Forms`, `FormsAdd`, `FormsEdit`, `FormsRow` | A derived browse over Customer, the add and edit customizations that each merge two ancestors, and the row form they share |

## The three connection shapes

Steps 6 and 7 use the first of three, and it is the one a deployment uses. The other two put the server inside the client's own process, and both are worth running at least once because nothing else in the tree does.

| Alias kind | What it does | What to watch |
|---|---|---|
| **Connection** | Reaches a server in another process over the listener. This page's main path. | Nothing special. |
| **In-process, embedded** | The client builds a `Server.Server` of its own from an instance's configuration and talks to it directly. No sockets, no listener. | It needs an instance that already exists and already has its libraries registered. |
| **In-process, not embedded** | The same server, plus the WCF service host and the listener, all inside the client process — so other processes can reach it. | It binds the instance's ports, so nothing else may be serving them. |

**Give the in-process aliases an instance of their own**, and populate it before the client ever opens it. The simplest way is to serve it out of process for a minute:

```
C:\DataphorRun\bin\DAEServer.exe -n InProcRun
C:\DataphorRun\bin\D4Runner.exe /Instance:InProcRun "RegisterLibrary('Frontend'); RegisterLibrary('TestFramework.Controls');"
C:\DataphorRun\bin\D4Runner.exe /Instance:InProcRun "Frontend.ExecuteScript('TestFramework.Controls', 'SetupSampleComponents');"
```

Then stop that server with Ctrl+C. A client pointed at an instance that is not in the list fails with *Instance not found*, and one pointed at an empty catalog fails at `Unknown identifier "Applications"`.

**Add the aliases** on the connect form's **Add...**, choosing **In-process** rather than **Connect**, naming the instance, and ticking or clearing **Embedded**. As in step 6 there is no command-line way to do it; the same throwaway program works, building an `InProcessAlias` with its `Name`, `InstanceName` and `IsEmbedded` instead of a `ConnectionAlias`.

Then start the client as usual, naming the alias:

```
C:\DataphorRun\bin\WindowsClient.exe -alias InProcEmbedded -application Sample02
```

Three things to expect:

- **The instance's own catalog and log are written by the client**, into `C:\DataphorRun\Instances\InProcRun`, one log per run. The embedded shape logs as far as `ServerStarted`; the non-embedded one goes on through `Creating WCF Service`, `Configuring Service Host`, `Opening Service Host` and `Starting Listener Service`.
- **Run them one at a time.** Two clients over the same in-process alias would both open the same catalog store, and in the non-embedded shape both would try to bind the same ports. Nothing stops you; the second one fails.
- **The non-embedded shape really is a server.** With the client up, `D4Runner.exe /Instance:InProcRun /Host:localhost "select Count(System.Sessions);"` connects to it from outside and answers.

## The client downloads an application's assemblies

When the client connects over a **connection** alias it downloads every file of the application's libraries and loads each assembly, into `<the client's bin>\LocalBin\<instance name>\`. It does not do this for an in-process alias, where the server is in the same process and there is nothing to download.

A file is downloaded only if the library's `.d4l` names the client environment on it:

```xml
<files.filereference filename="Something.dll" isassembly="True">
    <environments.string value="WindowsClient" xmlns="System,mscorlib" />
</files.filereference>
```

**The two ends read an empty list in opposite ways**, which is the trap here. The server loads a library's assembly when the list is empty *or* names `WindowsServer`; the client downloads a file only when the list names `WindowsClient`. So an empty list means "the server loads it and no client ever gets it", and the moment any environment is named the list becomes exclusive - a file needed on both sides must name both, as `tests/libraries/LibraryLoadingProbe`'s does.

No library shipped in this repository names an environment, because their assemblies are all server-side; the probe library carries the entry so that the path has something to exercise it. Add that library to an application as shown in step 5, start the client on that application, and the assembly appears in `LocalBin`.

## What each sample needs

`Sample.Components` is the element showcase and the cheapest thing to run: each of its forms builds its own session table in its source's `beginscript`, so the library needs no device, no data and no registration script.

| Library | Needs | In scope |
|---|---|---|
| `Sample.Components` | Nothing beyond the two commands above | Yes — this page's subject |
| `Sample.Rental` | Its own `SimpleDevice`, created by its scripts, and registration in a particular order | Yes — `SetupSampleApplications` |
| `Sample.DetailAdd`, `Sample.Forms` | Ordinary tables on the default memory device | Yes — `SetupSampleApplications` |
| `Sample.Forum`, `Sample.Pubs`, `Sample.Shipping` | A live SQL Server; each names a server of its own | No — out of scope for a by-hand run |
| `Sample.Common`, `Sample.Demo`, `Sample.IssueTracker`, `Sample.ScriptAction`, `Sample.SendEmail` | Not surveyed | No |

## What the data-shaped samples need

`Sample.Components` builds a session table in each form's own `beginscript`, so it needs no device and no data. The three samples `SetupSampleApplications` prepares are the other half: persistent tables, derived forms, customizations of derived forms, lookups and detail forms. Four things about them are worth knowing before changing that script or debugging a run.

**`Sample.Rental` has to be registered in a particular order, and the library is why.** Its shipped documents are the …Completed ones — `MainFormCompleted.dfd` opens `Form('Sample.Rental','BrowseMovieActor')`, and what the library holds is `BrowseMovieActorCompleted.dfdx`. The library carries its own reconciliation of that, `CopyCompleted.d4`, which copies all six …Completed documents onto their plain names and refreshes the document list. One of the six copies `RegisterCompleted` onto `Register`, and the shipped `Register` document is **empty**, so registering the library creates nothing at all. The order is therefore: register the library, run `CopyCompleted`, then run the copied `Register`, which runs the eighteen scripts that create the device, the generators, the tables, two views and the three operators the business gestures call. The setup script also sets the current library around those two calls, because `Frontend.ExecuteScript` does not change it and both scripts name operators unqualified and create their table variables in whatever library is current — which is what Dataphoria's current-library selector does for a person working in the IDE.

**That copy writes into the library directory.** `CopyDocument` creates a document file, so after a run `C:\DataphorRun\Libraries\Sample.Rental\Documents` holds six files the repository does not: `AddSale.dfdx`, `BrowseMovieActor.dfdx`, `MainForm.dfd`, `Register.d4`, `ReturnVideo.dfdx` and `SaleItemFrame.dfdx`. That is expected, and it is one more reason the whole run happens against the copy of the layout rather than against the build's own output.

**`Sample.Rental`'s data is on disk and survives a restart; the other two samples' data does not.** `CreateDevice.d4` creates `RentalDevice` as a `SimpleDevice` (the memory-device and SQL Server alternatives in that file are commented out), which writes one file per table variable into the instance's own `Data` folder — `C:\DataphorRun\Instances\SampleRun\Data\Sample.Rental.<Table>.dat` — as transactions commit. Stopping the server and starting it again leaves every row where it was. `Sample.DetailAdd` and `Sample.Forms` create ordinary tables on the default memory device, so their rows are gone after a restart and the two table-literal assignments in the setup script have to be run again; the rest of that script must not be, because registering a library twice fails.

**`Sample.Rental` needs the `SimpleDevice` library registered first.** Its own descriptor does not name it as a requisite — the commented-out SQL Server variant in `CreateDevice.d4` is the only place the library inserts a requisite of its own — so the setup script registers `SimpleDevice` before it registers the sample.

## Looking at the client at three display scalings

The client is resolution-aware: it draws at the real resolution of the display rather than being drawn at 96 dots per inch and stretched (`docs/architecture/frontend.md` says how). Nothing automated can check that it *looks* right, because every continuous-integration runner is at 96 dots per inch and the test process is deliberately resolution-unaware, so this is the pass a person does. Repeat it after any change to the client's own dialogs or to the layout engine.

At each of **100 %**, **150 %** and **200 %** display scaling:

- Set the scaling in Settings, then **sign out of Windows and back in**. The client reads the scaling the machine was signed in at - changing it without signing out leaves Windows stretching the window instead, which is correct in size but soft, and is not what you are looking at.
- Open, in this order: the connection form (start the client with no `-alias`), the alias editor (**Add**), the instance editor (**New...** on an in-process alias), the application list (an alias with more than one application), and the error dialog (anything that fails - a wrong password will do).
- Then open a form from each of the three data-shaped samples and go through browse, edit, insert and lookup, and open `Sample.Components`' element forms.

Look for a caption cut off, controls overlapping, a dialog taller than the screen, and a grid whose columns no longer line up. **Then compare, rather than hunt**: put each screen beside the same screen at 100 % and ask whether the spacing, the pictures and the icons are in the same proportion to the text. That is the question the design-dot rule answers (`docs/architecture/frontend.md`), and the screens where it shows are the ones with a picture or an icon in them - `Sample.Components`' element forms, the error list, the connection form's alias list - and any form a site has customised with its own margins. A `tree` element is one of them now: its indentation followed the display for the first time since `ui-dataphoria-fixed-sizes`, which found that `DBTreeView` had been left at the framework's own 19 dots, so check that a tree's levels are indented about as far as one of its rows is tall - `Sample.Components`' two hierarchy forms, `Sample11STH` and `Sample11MTH`, are the ones to look at. An image or an icon that looks small for its surroundings, or a margin that looks tight, is a fixed size that was missed. One in particular: the **hint line in the status bar** at the bottom of a form - move the mouse over a control that has a hint and check the text is whole, not a sliver. It was clipped at 200 % until the review of `feat-windows-client-dpi-awareness`, and the status bar is the one piece of a form's chrome that does not size itself. **And check a grid column's last character, at 100 % as well**, because the shortfall that cut it was there at every scaling: `bug-grid-column-clips-its-last-character` found the Year column of `Sample.Rental`'s movie browse showing `199` for `1999` and the `RentalAccount` browse's JoinedOn column showing a date with its last digit gone. That is fixed and nobody has yet seen it fixed on a screen, so those two columns are the two to read first; a column still cutting the end off its own values is a new finding. Write down what you saw, per screen; a screenshot is worth keeping in a scratch folder outside the repository, but the words are the record. One thing is known and is not what you are looking for: three explanatory labels in the alias editor wrap to one line more than they have room for at every scaling (`bug-dialog-captions-drawn-for-the-old-font`). The date lookup's calendar popup used to be on that list, cutting the bottom and the right-hand column off its calendar; it is fixed, so a popup that does not show a whole month, or that opens away from the box it belongs to, is a new finding.

## Running the development environment

Dataphoria is the IDE: the catalog browser, the D4 script editor and its result pane, the form designer and the debugger views, in one docked shell. It reuses the whole set-up above — the same build, the same copy of the layout, the same redirected instance list — and differs in two ways that matter. It needs no server started by hand, because its own first-run alias is an **in-process** one and the IDE *is* the server. And it keeps settings of its own in the user's application-data folder, which neither of the `DATAPHOR_` variables below redirects.

**All five steps below run today.** What the last pass saw at each of them, down to the counts and the timings, is recorded at the end of this section; read it before you start, so that you are comparing rather than discovering.

### Set up

Follow steps 1 to 3 of the procedure above — build, copy the whole layout outside the repository, point `DATAPHOR_INSTANCE_DIRECTORY` at a folder in the copy — and then, instead of starting the server, start the IDE out of the copy's `bin\`:

```
set DATAPHOR_INSTANCE_DIRECTORY=C:\DataphorRun\Instances
set DATAPHOR_ALIAS_DIRECTORY=C:\DataphorRun\Aliases
C:\DataphorRun\bin\Dataphoria.exe
```

**Never against `artifacts/layout/`.** A running server writes into its library directory and creates folders there, and an in-process alias means this program is a server.

`DATAPHOR_ALIAS_DIRECTORY` is what makes the run start from a machine with no alias configuration, which is the state the first step below is about; without it the IDE reads and writes the machine's own alias files. Two things neither variable redirects, so expect a real run to write them (setting `USERPROFILE` for the program does move both, but only if `AppData\Roaming` already exists under the folder it names; that is how `DataphoriaSmokeTest` keeps off them):

| Path | What the IDE puts there |
|---|---|
| `%APPDATA%\Alphora\Dataphor\4.0\Dataphoria.config` | Six settings: the window bounds and state, the last save and open directories, whether the analyzer expands on demand, and the help file name. **Not** the docked-window arrangement, which nothing saves |
| `%APPDATA%\Alphora\Dataphor\4.0\ScratchPad.d4` | The scratch pad document, auto-saved while the IDE is open |

The folder is `4.0` — major and minor — where the alias list two bullets down is in `…\Dataphor\4\`, major only; both are version-specific, so a 3.1 installation's own files in `…\Dataphor\3.1\` are untouched. (Measured 2026-11-29 by running the IDE: `PathUtility.UserAppDataPath()`, which the IDE's settings and scratch pad go through, is version-specific, while `AliasManager`'s paths are major-specific. This page said `…\Dataphor\4\` for the IDE's pair until then.)

### What to walk through, and in this order

Each step depends on the one before it.

1. **First run with no configuration at all.** With the instance list and the alias list both redirected to empty folders, the connect form should offer the default in-process alias that `Dataphoria.EnsureServerConnection` creates for an empty alias list, and accepting it should create the instance, start a server inside the IDE's own process and reach the catalog. This is the path the `DataphorServiceHostFactory.BuildCall` registration in `Program.Main` exists for: that alias is **not** marked embedded, so it starts a full server with network endpoints, which raises `ClientException` 121137 when no host program has installed the call.
2. **The object tree.** Expand the server node, Libraries, a library's schema lists, Documents and Security. Read each level's right-click menu — captions, separators, accelerators, the bold default item — and then use them: Refresh on a list, F5, double-click a table (Browse), Enter on a library (Set as current), Show generated and Show system objects toggled and refreshed, Emit create script. These run catalog statements, so this step also checks *when* they run.
3. **The script editor.** The scratch pad opens on connect; its failures land in the Errors/Warnings pane rather than stopping start-up, so look there. Check that D4 syntax colouring is on — that is what the five `.xshd` definitions beside the executable are for, and a missing one leaves every document plain with no error anywhere. Then type a statement with a known result and execute it; read the result pane; execute one selected line; make an error and check it reaches the Errors/Warnings pane and the editor's status line; save the document; and execute a long-running script and press Cancel. Cancel is the honest check that the **server process** stopped, not that the editor's buttons re-enabled — they re-enable either way — so confirm it through `System.Processes` in a second editor.
4. **Two engines in one process.** An in-process alias puts a client-side and a server-side engine in the IDE's own process, which is the situation `bug-object-id-counter-is-process-wide` was found in. Create and drop objects from the object tree and from a script in the same session and say whether anything looked wrong.
5. **Everything else, briefly.** The About box, the Documentation menu item (whose target does not ship — see [the migration notes](../migration-notes/extensions-user-interface.md)), Connect and Disconnect and reconnect, and the docked windows: show, hide, auto-hide, float and re-dock the Explorer and the Errors/Warnings panes. **The arrangement is not saved**, by this version of the docking library or by the one before it — nothing in the IDE calls the library's layout persistence and `Dataphoria.config` holds no layout — so a restart comes up in the start-up arrangement whatever you leave it in.

**And look at it at three display scalings**, which has a procedure of its own in the next section.

Then try each of the three other tools once — form designer, debugger, query analyzer — and write down what each did. Each has had a pass of its own since, in the three sections at the end of this page; the debugger's needs a second client and a recipe of its own. There is no schema designer to try: it was an unfinished tool that no project compiled and nothing in the program could open, and `ui-dataphoria-schema-designer-retire` deleted it on 2026-11-30.

### Looking at the development environment at three display scalings

The IDE is resolution-aware: it draws at the real resolution of the display rather than being drawn at 96 dots per inch and stretched. `docs/architecture/high-resolution-dataphoria.md` says how, and `docs/architecture/high-resolution-dataphoria/plan-diagram.md` covers the query plan diagram, which is the one surface in the program that works out its own coordinates. Nothing automated can check that any of it *looks* right - every continuous-integration runner is at 96 dots per inch and `tests/UI.Tests` is deliberately resolution-unaware - so this is the pass a person does, and it is the only thing that can answer whether the proportions are right. Everything the program converts is the identity at 100 % by construction, so 150 % and 200 % are where it shows. Repeat this after any change to a size this program writes as a number.

At each of **100 %**, **150 %** and **200 %** display scaling:

- Set the scaling in Settings, then **sign out of Windows and back in**. The program reads the scaling the machine was signed in at - changing it without signing out leaves Windows stretching the window instead, which is correct in size and soft, and is not what you are looking at.
- Start the IDE as *Set up* above describes, against a copy of the layout, and **use** each tool rather than only showing it. In this order: the **object tree**, expanded two or three levels with a right-click menu open on a node; the **script editor**, with a statement written, executed and its result read, and the completion list opened with Ctrl+Space; the **form designer**, with a document open, an element picked from the palette and clicked into the node tree, a property edited through the property grid - which is what opens the twelve design-time dialogs of the control library - and the form saved; the **query analyzer**, with a plan analyzed, a node drilled into and the breadcrumb walked back out; and the **debugger**, attached from a second copy of the IDE, with a breakpoint hit and the call stack and variable list read ([what the debugger does today](#what-the-debugger-does-today) is the recipe).
- Look for a caption cut off, controls overlapping, a label clipped by the one above it, a dialog taller than the screen, and anything that is half the size of what it sits beside.

**Then compare, rather than hunt.** Put each screen beside the same screen at 100 % and ask whether the spacing, the icons and the pictures are in the same proportion to the text. The screens where it shows: the **object tree** (icons against row text, levels indented about as far as a row is tall); the **Dataphor Explorer pane**, which should open about as wide relative to its tree as it does at 100 %; a pane **dragged out of the shell** into a floating window, which should open about twice the size at 200 %; the form designer's **node palette**, where the pointer row and the element rows should each hold their icon and their text without clipping; the **script editor's completion list** (type a dot after a library name), whose icons should match its text; the **About box**'s module list, whose two columns should fill its width; **dragging a node in the node tree**, where the insertion line should start just left of the icon rather than through it and the auto-scroll band near the top and bottom edge should still be reachable; and one of the **property editors** the property grid opens, whose buttons should sit inside it.

**The query plan diagram is the screen this section exists for**, because it is the only one whose geometry is arithmetic rather than a layout. Analyze a statement with some shape in it (the one in [what the query analyzer does today](#what-the-query-analyzer-does-today) draws 23 nodes), and compare against the same plan at 100 %: a node box against its own caption, the gap between two rows against the height of one, how far a child is indented under its parent, the rounded ends of an instruction node, the triangle under a node that has children, and the lines from a parent to a child meeting the box rather than stopping short of it. Then zoom into a node and read its attribute table - the header rule, the row spacing, and the small framed box a cell too narrow for its text is drawn as. **Then click a node near its right-hand edge and confirm that it is that node that opens.** A half-converted surface draws a box in one place and tests the click in another; that gesture is the only thing that catches it, and nothing automated can replace it.

Known, and not what you are looking for: the docking library's own pane captions and document tabs grow by less than the display does, because its theme's internal gaps are fixed; and the shadow under a plan node box, like the hairline borders everywhere else in these two programs, stays one dot wide however the display is scaled. Both are recorded in `docs/architecture/high-resolution-dataphoria.md` and the page beside it.

**What this pass has found so far.** Nobody has yet run it: no one has looked at the running program on screen at any scaling since it became resolution-aware. What *has* been done, by `ui-dataphoria-dpi-awareness` on 2026-11-30, is the plan diagram's half of it, without a screen: one build of the drawing engine was run twice on a 200 % display, resolution-unaware and system-aware, and asked to draw itself into bitmaps. At 192 dots per inch a node box is 500 by 72 on 80-dot rows against 250 by 36 on 40-dot rows at 96 - exactly twice, with the captions, the indentation, the connectors and the rounded ends in the same proportions - and every number at 96 is what it was before the work. With the row height and indentation put back to their design dot counts at 192, which is the shape the diagram had before, the boxes are squashed around their own captions and the rows sit tight against each other. What that cannot show is the click, the rest of the program, and 150 %.

### What a run does today

Measured 2026-11-29 by `ui-dataphoria-port`, Debug layout, this procedure exactly, on a machine with no Dataphor 4 configuration of its own. All five steps are reachable and the gate they serve — the development environment opens, edits and executes — holds. **Two defects were found and fixed in that pass**; both are described where they bit, below.

**1. First run with no configuration.** Before the connect form appears the IDE writes one file into the redirected instance folder: `ServerConfigurations.config`, holding a single instance named `LocalInstance` on port 8062 whose library directory is the copy's own `Libraries\`. The connect form then offers exactly one alias, *LocalInstance (LocalInstance) - In Process*, with **Admin** as the user and an empty password. Accepting it built the catalog and reached the object tree in about 40 seconds; a later reconnect in the same session took 4. The instance log reads *Opening Service Host* and *Starting Listener Service*, so this really is the **non-embedded** in-process path — a full server with network endpoints inside the IDE's own process — which is what the `DataphorServiceHostFactory.BuildCall` registration in `Program.Main` exists for, taken here for the first time. Accepting also writes `Aliases.config` into the redirected alias folder, with `isembedded="False"`. The shell then shows the object tree (the server node over Applications, Libraries and Security) and opens the scratch pad.

**2. The object tree.** Every level's right-click menu matches `ObjectTreeMenuTest` in `tests/UI.Tests` item for item — captions, separators, shortcuts (Insert, F5, F2, Ctrl+F2, Del), the disabled items and the bold default. Checked by hand: the server node, the library list, the security list, the application list, a registered and an unregistered library (the two differ exactly as the refresher says they should — *Register*/*Unregister* captions, *Set As Current* disabled on an unregistered library, *Detach* and *Upgrade* disabled on a built-in one), the schema root, a schema list, a table, a device with its *Reconciliation Mode* submenu (*Command* checked), the document list, and a form, a D4 and an image document. They all run their catalog statements: *Refresh* on the library list re-read 36 libraries in 2 s and kept the node open; F5 on a schema list cleared it and re-read 48 system tables on the next expand; the two filter toggles took the operator list from 843 to 1,078 with generated objects shown — the same 1,078 the throwaway spike harness's smoke run reported on 2026-11-29, before the harness was deleted — and to 0 with system objects hidden; *Emit Create Script* on a table opened a new editor holding its `create table` statement, syntax-coloured; double-clicking a table opened a derived browse form over it; and Enter on a registered library set it as the current one, which the tree shows by drawing the caption bold. Re-reading the operator list is the slow one: about 10 s to show the generated operators and about 35 s to drop back to none.

**3. The script editor.** The scratch pad opens on connect, D4 colouring is on (the five `.xshd` definitions are beside the executable), and the editor's own menus and tool strip are merged into the shell — *Edit*, *Script* and *Export* beside *File*, and Execute, Prepare, Analyze and Cancel on the strip. Execute is **Ctrl+E**, not F9; F9 is *Set Breakpoint*. `select 6 * 7;` printed `42` in the Results pane with its prepare and execution times, and the status bar read *Script Executed Successfully* beside the elapsed timer. Executing one selected line ran only that line. A statement naming an object that does not exist put *(Application:105167) Unknown identifier* in the Errors/Warnings pane with the full server-side stack in the detail pane below it, and *Script Failed* on the status line. Save wrote the scratch pad to `%APPDATA%\Alphora\Dataphor\4.0\ScratchPad.d4`. **Cancel stops the server, not just the buttons**: a counting loop was started in a second editor, `select Count(Processes);` in the first read 7 where it had read 6, *Cancel Execute* put *Execution Canceled.* on the status line, and the same query then read 6 again. **Re-observed on 2026-11-30 against the replacement editor control** (`37.5-ui-editor-and-docking` made it the `ICSharpCode.TextEditorEx` package): colouring, execution, the result pane and Cancel behave as above, and three keyboard facts are worth having before you drive it. **Ctrl+Space** opens the completion window over the live catalog and **Tab** is what inserts the selected item - **Enter closes the window without inserting**. The six block-navigation shortcuts all work: Ctrl+`,` and Ctrl+`.` move the caret between `//*` boundaries, Ctrl+D selects the block, Ctrl+Shift+`.` and Ctrl+Shift+`,` move the selection, and Ctrl+Shift+`/` toggles a delimiter onto a line and off again. And **F9 draws a breakpoint in the gutter, but executing that same script here will never stop at it** — not because anything is broken, but because an environment cannot debug its own session. See [what the debugger does today](#what-the-debugger-does-today), which is where a breakpoint is made to stop something.

**4. Two engines in one process.** Creating a table and inserting a row from a script, seeing it in the object tree after a refresh, browsing it (the derived form showed the inserted row), dropping it from the tree through the *Confirm Drop* form, and then creating, filling, counting and dropping it again from a script — all in one session, with a server-side and a client-side engine in the one process. Nothing was out of order; this is the configuration `bug-object-id-counter-is-process-wide` was found in, and its fix holds here.

**5. Everything else.** The About box opens on version 4.0.0.0 with its three links and its assembly list; two cosmetic faults in it are **older than the modernization** — the copyright sign is a replacement character in the source as far back as the repository goes, and the first link and the licence line are clipped by the label above them. **The About box has two links now**, since `bug-help-menu-links-point-at-a-dead-domain` (2026-12-08): the first opens the project's own address at `github.com/dataphor/Dataphor` and sizes itself to it, the newsgroup link below it is gone, and so are the three Help items that opened web pages of the retired vendor - none of those addresses answers, measured that day. The editor credit's link is untouched, and so is *Dataphor Documentation*. *Dataphor Documentation* raises the IDE's own exception dialog with a `Win32Exception` under `Dataphoria.OpenWithShell` and the message *Unable to open help file (…\Documentation\Dataphor.chm). It may have not been installed.* — which is the shell-execute path working and the help file not shipping, as `docs/migration-notes.md` records. **That observation predates `ui-dataphoria-help-points-at-the-docs` (2026-12-02)**, which pointed the item and F1 at the documentation the product has: the installed `docs\README.md` beside `bin\` when it is there, otherwise the project's address in a browser, and the error only if that fails too. A run from a build tree, as this pass was, takes the second of those - no `docs` folder sits beside the binaries and none ever will. *Disconnect* closes the open documents (asking about each modified one), clears the tree, reverts the window title and turns *File > Disconnect* into *File > Connect*; reconnecting from there took 4 s and reopened the scratch pad. Ctrl+F6 moves between open documents.

**The three other tools, one try each.** (It was four when this pass was run; the schema designer has since been retired, for the reason the paragraph below gives.) The **query analyzer** works: *Analyze* on `select Devices;` opened a plan diagram (a *Plan* root over *Cursor* over *BaseTableVar*) and merged its own tool strip — zoom in, zoom out, expand on demand. Its document tab was captioned *BaseForm*, the name of its base class, rather than anything about the plan; `ui-dataphoria-analyzer` fixed that on 2026-11-30 and drove the rest of the tool — see [what the query analyzer does today](#what-the-query-analyzer-does-today) below. The **form designer** did not open in this pass: double-clicking a form document raised the exception dialog with `NotSupportedException` — *BinaryFormatter serialization and deserialization are disabled within this application* — from `Ascend.Windows.Forms.Properties.Resources.get_NavigationPaneChevron` under `ToolBox.InitializeGroupView`, which was the open Ascend half of plan defect K48; the IDE stayed usable afterwards. **It opens since `37-ui-toolbox-replace-ascend` later the same day**, which rebuilt its palette out of a framework list and deleted the Ascend binaries — see [what the form designer does today](#what-the-form-designer-does-today) below. The **schema designer** was not reachable, and has since been **retired** rather than fixed: its source was compiled by no project, and the catalog's nine registered designers (`select Frontend.Designers;`) name the analyzer, the form designer, the custom form designer and the text editors, and nothing with *Schema* in its class name — so `ui-dataphoria-schema-designer-retire` deleted the folder on 2026-11-30, and nothing in the program lost a capability. The **debugger views** — *View Sessions* and *View Processes*, on the Debug menu and tool strip — were enabled when connected, reached their handler and appeared to **show nothing at all**. `ui-dataphoria-designers` found out why on 2026-11-30: they were being shown *collapsed*, as a sliver tab on the bottom auto-hide strip beside *Errors/Warnings*, which is very easy to miss and is what `Show` alone does to an auto-hidden pane. They are docked panes now — see [what the debugger does today](#what-the-debugger-does-today).

**The first defect: the shell had stopped hosting its documents as MDI children.** `Dataphoria` reaches its open documents only through `MdiChildren` and `ActiveMdiChild` — that is how an editor's menu, tool strip and status bar are merged into the shell, how *Save All* finds modified documents, and how *Disconnect* closes and disposes them. The docking library this shell uses defaulted to `DocumentStyle.DockingMdi` at version 2.2 and defaults to `DockingWindow` at 3.1, and `Dataphoria.Designer.cs` had never set the property, so after `ui-docking-replace` there were no MDI children and every one of those behaviours was silently dead — no *Script* menu, no Execute button, no shortcut, nothing saved, nothing closed. The designer now sets `DocumentStyle.DockingMdi` outright.

**The second defect: the program could not exit.** Closing the window left it at *Disconnecting…* forever, with its user-interface thread blocked in `NetTcpServiceHost.Stop` under `ListenerServiceHost.Dispose` — a continuation posted back to the blocked thread's own synchronization context. The stop now runs on the thread pool, the fix's reproduction is `HostStopSynchronizationContextTest` in `tests/DAE.Server.Tests`, and the IDE exits in 4 seconds.

**One piece of step 5 was not driven, and the next pass should drive it.** Show, hide, auto-hide, float and re-dock of the Explorer and Errors/Warnings panes were last exercised by `ui-docking-replace`, and that was *before* the document-style fix below. `DockingMdi` is the one mode where the dock panel has an MDI client sitting in the document area, which is exactly what a floating or auto-hidden pane has to share the window with, so that coverage no longer carries over. Both panes were open, used and read from throughout steps 1 to 4, so they dock and draw; what is unverified is the four gestures. This is the configuration the product shipped under for its whole life at version 2.2, so it is expected to work — check it rather than assume it, and say so either way.

**What such a run writes, and nothing else.** `ServerConfigurations.config` and the instance's catalog, library data and logs in the redirected instance folder; `Aliases.config` in the redirected alias folder; and the two files under `%APPDATA%\Alphora\Dataphor\4.0\` — `Dataphoria.config` with the window state and bounds, and `ScratchPad.d4`. `%ProgramData%\Alphora\Dataphor` was byte-for-byte identical before and after, and so was the `Libraries\` folder of the layout the copy was made from, both checked file by file.

### What the form designer does today

Measured 2026-11-29 by `37-ui-toolbox-replace-ascend`, same procedure, on `Sample.Components`' `Sample01` document. Opening it is step 2's gesture: select the document in the Explorer pane and press Enter (or double-click it). The designer opens with four docked panes — the node tree, the node palette, the properties grid and the form itself.

**The palette** is one list. The *Pointer* row sits above it on its own, and below it come the four categories the shipped node types declare — *Non Visual* (9 entries), *Actions* (23), *Static Controls* (11) and *Data Controls* (24), 67 in all — each as a group header you can collapse and expand, and all four were collapsed and expanded again. Picking an element highlights it, clears the Pointer row and puts the element's description on the status line (*Displays static text.* for `StaticText`; an element whose class carries no description clears the line instead, which is what `Column` does). The highlight stays drawn after the pick moves focus to the node tree, which matters because the palette is not a drag source: the gesture is pick here, then click in the tree, and the highlight is the only thing saying the next click will insert something.

**Inserting.** With an element picked, clicking a node in the tree inserts it there and the palette disarms, the Pointer row going back to armed. Shift-picking arms the element for *multi-drop* — it stays armed across inserts, and two `StaticText` nodes were added to one container that way — and the armed item is drawn in bold so that it reads differently from a plain pick. Escape disarms the palette while the palette has focus; clicking the Pointer row disarms it from anywhere. **Escape disarms it from anywhere in the designer as well, since that ticket's review**, which found that the measured gesture above is nearly unreachable: picking an element ends by focusing the node tree, so by the time there is something to disarm the palette no longer has the focus Escape needed. That is handled on the designer window now rather than only on the palette, and is read from the key routing rather than re-driven on screen - the sentence before this one is what was measured.

**One thing to know if you drive this from a script rather than by hand**: the tree computes where to insert from the mouse's own movement, so a click that teleports the cursor onto a node with no intervening move inserts nothing — it disarms the palette and does nothing else. Move the cursor onto the node first.

**Reloading the palette** happens whenever the designer's session is re-prepared — *Configure → Designer Libraries*, opened and closed, does it for every open designer. The palette came back with the same four headers and the same 67 entries, with no empty header left behind and no entry outside a group.

### What the rest of the form designer does today

Measured 2026-11-30 by `ui-dataphoria-form-designer`, same procedure, against a copy of the layout with `Sample.Components`, `Sample.Rental`, `Sample.DetailAdd` and `Sample.Forms` registered. The section above is the palette; this is everything else. **Everything named here worked**, with the exceptions called out as defects at the end.

**Set the instance up with one sample set, not both.** `SetupSampleComponents` and `SetupSampleApplications` both register libraries that declare an operator named `GetNextGenerator`, and `Sample.Components`' `Sample01` calls it unqualified in its `beginscript`. Register both sets in one instance and that script stops compiling - *(Application:105210) The call "GetNextGenerator(System.String)" is ambiguous* in the Errors/Warnings pane - the form's source never opens, and its grid is empty. That is an accident of running the two sample sets together rather than a product defect, but it costs an hour if you do not expect it; it is also how the save defect below was found.

**Opening a document.** Select the document in the Explorer and press Enter. The designer opens with its four panes - node tree, palette, properties, form - and the form pane holds the **live** form, with real data where the source opens: a derived browse over `Sample.Rental.Movie` showed its rows, its search bar and its Add/Edit/Delete/View buttons inside the pane. Forms of each shape were opened: `Sample.Components`' `Sample01` (group, row, column, text box, trigger, grid, and a notebook inside its embedded `Docs` frame), a derived browse (grid, search bar, lookup menus, actions), `Sample.Rental`'s `MainForm`, and two customizations - `BrowseMovieActor.dfdx` (grid, filter group, script actions) and `AddSale.dfdx` (an embedded detail). Every node in the tree and every row in the palette draws its icon; a missing one would be a silent blank, which is why `FrontendClientEditorAttributeTest` now counts them instead.

**Editing through the property grid.** A string, an enumeration and a boolean were changed on a text box (`Title`, `TitleAlignment`, `AcceptsReturn`); the first two were visible in the form pane at once - the caption changed and the title moved from above the box to beside it. There is no collection editor to drive on a node: grid columns are *child nodes*, not a property, and `GridColumnCollectionEditor`, `ColumnNameEditor` and `PasswordEditor` are attached to the control classes rather than to any Frontend node, so a form designer's property grid never opens them. (`AdornExpressionDesigner`, which earlier notes mention, is not a type in this repository at all.) What the property grid does reach is `MultiLineEditor` - on about thirty node properties - and Dataphoria's own `DocumentExpressionUIEditor`.

**The multi-line editor opens a second document.** Clicking the `...` on `Source1.BeginScript` opened a **second document tab**, captioned `Source1.BeginScript`, holding the script with D4 colouring. Typing a line into it and pressing Ctrl+S put the edited text straight back on the node - the property grid showed the new first line - and marked the form designer modified, which its close prompt then proved. The other direction works too: with a text editor open on a `StaticText`'s `Text`, deleting that node in the tree closed the text editor tab with it.

**Reordering and deleting.** Delete removes the selected node. A node was dragged out of one container into another - a trigger from a row into the column above it - and the form pane redrew to match: the two panes stay in agreement.

**Save, close, reopen.** A save writes the document, and *Open With...* on the Explorer node offers three designers for a `.dfd` - DFD (Form Designer), Text (Text Editor) and XML (XML Editor) - so the saved file can be read as XML in the next tab, with colouring. Opening the same document again while a designer has it does **not** open a second designer: the form designer simply comes forward, and choosing a different designer for it asks *"Another designer is editing this document. Close the existing designer and open the document using the selected designer?"* with Yes and No.

**Closing a modified designer** raises *"The document ('…') was modified, save changes?"* with Yes, No and Cancel. All three were driven: Cancel leaves everything open, Yes writes the document and closes both the designer and the property text editor that depended on it, and No closes without touching the file (checked by hash).

**The three live-designer entry points.** A launched form carries the designer actions on its own **Form** menu. A form launched from a *document* (select it in the Explorer and press F9) offers **Edit...**, **Edit Copy...** and **Customize...**; a derived form, which has no document, offers the last two only. Each opens a designer over the running form's own host node, which the caption says: *Edit* gives **Live Designer - .Sample.Rental:…** and *Edit Copy* and *Customize* give **Live Designer - Untitled**. Customize builds the `dfdx` designer, Edit and Edit Copy the `dfd` one. Invoking a second one on the same running form is refused with *"Only one designer is allowed to be open on a form."* (error 124120) in the environment's own exception dialog, and the environment stays usable. Closing a live designer hands the form back as a window of its own.

**The customization designer.** `BrowseMovieActor.dfdx` opened with its ancestor merged in, the form live and populated. Changing the form's `Text` and saving wrote a `<dilx>` holding the ancestor expression and the **difference only** - not the whole merged form - and reopening it showed the change. That is the `.dfdx` compatibility surface, end to end.

**Two engines in one process.** With a designer open, a script in another tab created a table, inserted a row and counted it; a second process reached the same in-process server over the listener and read the same count; the table was then dropped. Nothing was out of order.

**Two defects were found in the save path, and both are filed.** Open a form whose source cannot open and press Save with no edits, and the document gains `enabled="False"` on that source - which disables it for good, on every later load - and an `<errorlist.compilerexception …/>` element that is the form's run-time error list written out as content (`bug-form-designer-save-writes-the-forms-runtime-state`). Separately, open a document holding an element or an attribute the designer cannot load - it says so clearly at load time, *"Class (notarealnode) not found."* and *"Member (notarealattribute) not found for class (…StaticText)."*, as warnings in the Errors/Warnings pane, and carries on - and the next save writes the document back **without them**, with no warning at the moment they are lost (`bug-form-designer-save-drops-what-it-could-not-load`). Reopening a document that carries an `errorlist` element reports only *"Object reference not set to an instance of an object."*, with no file, element or line.

**One defect was found and fixed in that pass**: the node tree drew no insertion feedback at all. The custom painting in `Alphora.Dataphor.Dataphoria.TreeView` is driven by a Win32 notification whose structures declared four pointer-sized fields as `int` - right in the x86 build this program shipped as, wrong the moment the port made it 64-bit - so the notification was never recognised and the draw filter never ran. With the field types corrected, hovering an armed element over a node that can hold it paints the row, hovering near a node's edge draws the insertion line with its end caps, and the selected node is drawn the way the code always meant it to be, as a translucent fill with an outline rather than the plain system highlight.

**What was not driven.** A node type in an application's own assembly: no library in this repository has one, so the download-and-`Assembly.LoadFrom` path was read rather than run. Display scaling is not part of this pass either; it has one of its own, under [looking at the development environment at three display scalings](#looking-at-the-development-environment-at-three-display-scalings), and the form designer's palette, node tree and property editors are on its list.

### What the query analyzer does today

Measured 2026-11-30 by `ui-dataphoria-analyzer`, same procedure, Debug layout, against a redirected copy. This is the second pass over the tool and the first that drove anything beyond *Analyze* on a three-node plan. **Everything named here worked**, with the exceptions at the end.

**The gesture.** The analyzer is reached from the script editor: put a statement in the editor and press *Analyze* on the tool strip. It opens as a document tab of its own, so the editor stays open beside it. The other way in is a saved plan document - see *Saving and reopening* below.

**The caption.** The tab and the window now read *Analyzer* and then the document: *Analyzer - Untitled* for a plan opened from the editor (which has no buffer), *Analyzer - AnlzPlan.pla* once saved to a file, *Analyzer - .General: AnlzPlanDoc* once saved as a document. Before this pass they both read *BaseForm*, the name of the base class every designer document derives from: the analyzer set only `Text`, and the docking library shows `TabText`, which `BaseForm.Designer.cs` had assigned that literal. The other two designers had the mirror of the same fault - they set `TabText` and left `Text` at the literal, which is what accessibility and the MDI child window report - and all three now set both.

**What a plan with shape in it draws.** `select ((AnlzA where Name <> '') join ((AnlzB group by { AID } add { Sum(Amount) Total }) rename { AID ID })) order by { Name desc };` over two small base tables drew 23 nodes in a tree with real branching: *Cursor* over *Order* over *Join*, whose left arm is *Restrict* over *BaseTableVar* and a *StringNotEqual* over *StackColumnReference* and *Value*, and whose right arm is *Order* over *Rename* over *Aggregate* over *Project*, *Order*, *BaseTableVar* and an *AggregateCall* with a *Restrict* and a *BooleanOr*/*BooleanAnd*/*IsNil* condition under it. Three node shapes are drawn and all three were seen: a plain pale-green box for an ordinary node, a **pink** box for one the device can answer (`DeviceSupported="true"` - the three `BaseTableVar` nodes here), and rounded ends for an instruction.

**What a node shows when you zoom into it.** Click a node and press `+` (or the tool strip's *Zoom In*) and the surface is replaced by that node's detail box: an attribute table - ID, Statement, Class, Description, Category, Type, Characteristics - over a notebook with one tab per group of child elements, *Keys*, *Orders* and *Columns* for the *Join*. The detail box keeps the node's own colour, so a device-supported node's detail box is pink too. A table cell whose text does not fit is drawn as a small framed box; zooming into that one opens the whole value in a read-only script editor with D4 colouring, which is how the formatted `Statement` of a node is read. The bar across the top is a breadcrumb - *Plan > Join > Text* - and it is **display only**: clicking a crumb does nothing, and `-` or the tool strip's *Zoom Out* is what goes back up.

**Zooming past either end does nothing, which is what it should do.** Five `+` presses on the deepest surface leave the breadcrumb at *Plan > Join > Text*; three *Zoom Out* presses past the root leave it at *Plan*. Nothing empties and nothing raises.

**Expand on demand, and that it is remembered.** With it on (the shipped default) the plan opens as its root chain with an expander under the last node; with it off the whole tree is drawn at once. The setting is written to `%APPDATA%\Alphora\Dataphor\4.0\Dataphoria.config` as `Analyzer.ExpandOnDemand` when the analyzer is disposed, and read back in its constructor: it was turned off, the IDE closed and restarted, and a plan opened in the new process came up with the whole tree drawn.

**Saving and reopening.** *Save As File* writes a `.pla` (28 KB for the plan above) through a file dialog filtered to *Dataphor Execution Plan (\*.pla)*. *Save As Document* opens the environment's own derived form - library name prefilled with the current library, document type prefilled `pla`, description *Dataphor Execution Plan* - and writes the document into the library. Both update the caption. The catalog registers the `pla` type against this designer, so double-clicking the saved document in the Explorer reopens it in the analyzer with the plan drawn, in the same session and in a later one. That is the only path through `Analyzer.LoadPlan` other than *Analyze*, and the only path through `SavePlan` at all.

**A statement that cannot prepare does not open an analyzer.** *Analyze* on `select NoSuchTableAtAll where Zork > 1;` put *Script Analysis Failed* on the status line and *(Application:104229) Unable to execute the plan because it was not successfully compiled.* in the Errors/Warnings pane, with *Unknown identifier "NoSuchTableAtAll"* in the detail pane below it. No empty analyzer tab appeared.

**The menu and tool-strip merge holds.** Switching between the analyzer and a script editor with Ctrl+F6 eight times, both ways, left the shell carrying exactly the right set every time: with the analyzer in front, *File View Configure Debug Help* and 23 tool-strip buttons including *Zoom In*, *Zoom Out* and *Expand On Demand*; with the editor in front, *File Edit View Script Export Configure Debug Help* and 33 buttons including *Execute*, *Prepare*, *Analyze* and *Cancel Execute*. Nothing accumulated: the File menu held the same 16 entries after the eighth switch as after the first. One oddity in that menu is **original, and shared with the script editor**: a designer's *Save*, *Save As File...*, *Save As Document...* and *Close* are appended **after** *Exit* rather than sitting beside *Save All*, because their `MergeIndex` values (60 to 120) are larger than the number of items in the shell's File menu, and Windows Forms treats `MergeIndex` as a position in the target collection rather than as a sort key.

**The background colour is deliberate.** The plan surface draws on a saturated blue-violet (`Color.FromArgb(148, 148, 255)`) that no other part of the product uses, and the breadcrumb bar above it gradients to `Color.Thistle`. Both lines are unchanged from the 2008 open-source import, so this is the look the tool shipped with for its whole life, and there is a `NOTE:` at the site saying so. Nothing here should be "fixed" to match the rest of the shell without someone deciding to.

**Two cosmetic faults, both older than the modernization, both left alone.** The notebook that carries a node's *Keys*/*Orders*/*Columns* tabs **does not mark which tab is showing**: `Notebook.PaintTab` in `DAE.Client.Controls` takes an `isActive` argument and never reads it, so the selected tab differs from its neighbours only by being painted last, over their overlap, and by the focus rectangle when the notebook has focus. The same control draws application forms, so changing it is a change to how shipped applications look rather than an IDE fix. And the analyzer's *Zoom In* needs the plan surface to still hold the keyboard focus - `DesignerControl.GetZoomable` reads `GetFocus()` - which holds for a real mouse click on the tool strip but **not** for a UI Automation `Invoke` on the button, so a scripted pass that invokes it will report the button doing nothing where a person's click works.

**One thing happened once and did not happen again.** The first *Execute* of the first session did not finish within five minutes and was cancelled (*Execution Canceled.* on the status line, and the statement had not run). Everything after it was instant, and in a second cold session the first script and the first DDL each took under 60 ms. The harness had sent stray keystrokes into the object tree shortly before, which is the most likely cause; it is written down here because it was seen, not because it is known to be a product defect.

**What was not driven.** A plan that reaches a SQL back end: no SQL Server or PostgreSQL was configured for this pass, so the device-supported nodes seen here are the in-memory device's. Display scaling is not part of this pass: it has [one of its own](#looking-at-the-development-environment-at-three-display-scalings), and the plan diagram is the screen that section exists for. What this pass saw there is no longer true either way - it predates `ui-dataphoria-dpi-mode`, so at 200 % Windows was still bitmap-scaling the whole program and the diagram was legible but soft.

### What the debugger does today

Measured 2026-11-30 by `ui-dataphoria-designers`, Debug layout, two development environments against one out-of-process server. This is the first pass over the debugger since the port.

**Read this before you try anything: the environment debugs other sessions, not its own.** A breakpoint set in a script editor plus *Execute* in that same editor can never stop the script, and that is by design rather than a defect. The engine refuses to attach a debugger to its own session, because pausing parks every attached running process and that would include the one process that has to resume them; and it refuses any session a client did not open. The Sessions and Processes windows exclude the environment's own session from what they list for exactly that reason — everything they offer is somebody else's. Both refusals are original, from 2009. What the tool is for: open the document you want to watch in *this* environment, set breakpoints in it, attach **another** client's session, and the break happens when that client runs the document.

**The set-up, which is this page's steps 1 to 3 plus a second client.** Copy the layout outside the repository, point `DATAPHOR_INSTANCE_DIRECTORY` and `DATAPHOR_ALIAS_DIRECTORY` at folders inside the copy, then:

1. Start `DAEServer.exe -n <instance>` out of the copy's `bin`, so both clients reach one server over a socket and neither session is an in-process one. (An environment on a non-embedded in-process alias does serve the network, so one environment hosting and a second connecting to it works too; a separate server is simply easier to reason about.)
2. Register `Frontend` and make a D4 **document** to debug — a file in a library's `Documents` folder, not the scratch pad, which is a file rather than a document. `Frontend.CreateDocument('General', '<name>', 'd4')` creates one; its locator is then `doc:.General:<name>`, which is what both sides compute for the same document.
3. Start the environment against a connection alias to that instance. This one is the debugger.
4. Start a **second** client against the same instance: a second `Dataphoria.exe` is the most direct way to make a known document execute on a known line; `WindowsClient.exe` against a sample application is the realistic case.
5. In the debugger, open the document and press **F9** on a line. In the Sessions window, select the second client's session and **Attach**. Then make the second client execute that same document.

Telling the two sessions apart is worth a second: `select SessionID();` in each client's script editor says which is which, and the Sessions window lists every session but its own.

**What a break looks like.** The second client stops inside its execution and its editor stays responsive with *Cancel* armed. In the debugger: the Debug menu and tool strip switch to the paused set (Run, Step Into, Step Over and View Stack enabled, Pause disabled), the document opens at the breakpoint if it is not already open, the gutter draws the red breakpoint circle with the yellow current-line arrow over it, and the line is painted — dark red for the breakpoint, yellow from the reported line position for the current line. The Call Stack window shows the frame with its locator, line, line position and statement; the Stack window shows the frame's variables, named **positionally** (`Location0`, `Location1`, …) rather than by their D4 identifiers, which is the engine's doing and not a fault here; and the Debug Processes window lists every attached process with the one that stopped marked `IsPaused` and `DidBreak`.

**Stepping.** *Step Over* is **F10** and *Step Into* is **F11**. (F11 since this pass: the shell declared F12 on both *View > Dataphor Explorer* and *Step Into* from 2009, and the Explorer wins, so *Step Into* had never had a working shortcut. F12 still shows the Explorer.) Two things look odd until you know the engine: a statement that calls an operator holds **two** breakable nodes on the same line, its own and the call's, so one Step Into stays on the line and moves the line position before the next one enters the operator; and the first stop inside an operator is its `begin`, the block being a breakable node of its own. Stepping off the last statement of an operator surfaces in the **caller**, step over being depth-based rather than line-based. Selecting a different frame in the Call Stack window and pressing its **Select** button moves the current location and the arrow with it; clicking the row alone does not.

**The rest, each driven once and each working.** Attach and detach, by session and by process, from the tool strip, the context menu and a double-click, with the four buttons following the selected row. *Break On Start*, which stops the client at the first breakable node of whatever it runs next. *Pause*, which parks a running loop and reports `DidBreak` false — a pause is not a break. *Run*, which lets the client go. Disconnecting the environment with the debugger started drops the debugger with the session and leaves the windows empty but usable; reconnecting comes back with nothing attached.

The five debug windows are **docked panes at the bottom** since this pass. They were hinted auto-hide, which drew them collapsed to a sliver tab on the window's edge, so asking for one looked like nothing happening at all; a grid of sessions or a call stack is read continuously while stepping rather than glanced at like a notification, so they dock and stay. The Errors/Warnings pane, which is a notification pane, keeps its auto-hide hint.

**Two defects were found here. Both have since been worked - one below the environment, one in it - and neither fix has been driven by hand in the break-on-exception case yet.**

- **Break on exception showed you nothing, and the cause of that is fixed.** The three windows that read a stopped program came up empty and no arrow was drawn, because `Debug.GetProcesses()` carries an `Error` column and no client program could read an error value: it crossed the wire as BOP XML and `DataphorException` has no constructor BOP can call. The same thing broke `System.Reconcile()` from any client. `bug-a-stopped-programs-error-cannot-be-read-by-a-client` moved the type onto a conveyor that writes the error information the way the wire already describes a raised error, and `ErrorValueClientTest` in `tests/DAE.Server.Tests` pins a client and the engine agreeing about an error value. **These three windows have not been driven by hand since**, so if you drive the debugger, this is the part to look at: a break on exception should now fill them.
- **Attach could wedge the environment, and the one thing all three captures had in common is gone.** Three times in one day, pressing Attach left the window painting but answering nothing, for good. What the captured stacks shared was a client call that by design has no answer: every time the debugger was let run, the environment issued `.System.Debug.WaitForPause()` on a thread and a server process of its own, and that request sits in the server from the start of a debugging session until something stops it, over a connection whose send and receive time-outs are infinite. `bug-attaching-a-session-can-wedge-the-development-environment` replaced it with one long-lived thread that reads the debugger's own row every 500 ms, so the environment now holds nothing open. **The wedge itself was never reproduced under measurement**, so that is a design defect removed rather than a cause proved; if it happens to you, kill the program and capture it as the last paragraph of this page's development-environment section says.

**Driven again on 2026-11-30, after that change**, by the same recipe: two environments against one `DAEServer.exe`, with the second environment's session attached from the first. Attach returned in 131 ms, ticked `IsAttached` on the row and left the environment answering. Pause and Run were driven five times over and Detach and Attach three, each taking effect within the 500 ms the new wait reads at - the Debug tool strip switched to its paused set and back every time - and the environment's operating-system thread count was 22 before that series and 22 after, where the thread this replaced would have left one parked per unpause. **The two things the first pass never reached both work**: *Stop Debugging* reverted the whole Debug tool strip and freed the session, re-attaching restarted the debugger, and closing the environment while paused with a client held exited it in 1.0 s and left the second environment connected and usable. Not driven again here, because the first pass covers them: breakpoints, stepping and the five debug windows. Break on exception is still waiting for its by-hand check, as the bullet above says.

**One thing to know if you drive this from a script rather than by hand**: never tap ALT to bring the shell forward. It puts the menu strip into menu mode, whose message filter then eats every click and keystroke application-wide, and a shell that loses activation in that state (a Windows firewall prompt appearing, say) never leaves it — the program looks hung while its thread is still answering messages. Click its title bar instead.

**If the environment ever stops answering, take a dump of it rather than a sampled report.** `dotnet-dump collect -p <pid>` on both processes, and then `clrstack -all` in each, is what settles where a blocked thread actually is. A sampling profiler such as `dotnet-stack report` can under-report a thread that is parked in a wait, and that is exactly the question the three Attach captures of 2026-11-30 left open.

## When something goes wrong

**Read the client's own error list first.** A form that opens with a warning triangle at the right of its status bar has errors behind it; click the triangle and a window lists each one with its server-side stack. That list is where a failed `beginscript` shows up, and it is the difference between "the grid is empty" and knowing why.

**A failure before any form appears** arrives as the client's exception dialog — a red cross, the message, the server-side stack, and a `<< Details` button. That dialog is the product working; copy its text into whatever you are writing up.

**A defect may be in the server rather than the client.** Everything a form does, it does through D4. Before blaming a control, run the same thing through `D4Runner` against the same instance: if it fails there too, the client is not where to look.

## Cleaning up

Nothing of this run is inside the repository, and `git status` should be clean when you are done. To put the machine back as it was:

- Stop the server with Ctrl+C.
- Delete the scratch folder (`C:\DataphorRun`), which takes the instance list, every instance's catalog and logs, the written-to library folders, the downloaded help file and the `bin\LocalBin` download cache with it.
- Delete `%TEMP%\Dataphor\WindowsClientCache`, which holds one folder of cached documents per application.
- Delete `%APPDATA%\Alphora\Dataphor\4\Aliases.config` and `%ProgramData%\Alphora\Dataphor\4\Aliases.config` if you do not want the alias to persist — or run with `DATAPHOR_ALIAS_DIRECTORY` set, in which case the scratch folder took them with it.
- Delete `%APPDATA%\Alphora\Dataphor\4.0\Dataphoria.config` and `%APPDATA%\Alphora\Dataphor\4.0\ScratchPad.d4` if the development environment was run; neither `DATAPHOR_` variable redirects those two, so a run writes them unless `USERPROFILE` was moved as well.
- If you allowed `DAEServer.exe` through the firewall, remove the rule.
