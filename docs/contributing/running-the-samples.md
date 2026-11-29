# Running the samples

How to put a Dataphor form on screen: build the tree, start a server out of process, register the sample libraries, and run the Windows client against them. Written for someone who has just cloned the repository and has never started this system.

Everything here is by hand, and this page is what a person follows; the companion record of what each pass saw is the [node type checklist](node-type-checklist.md). The only automated test that opens a window of the shipped client is the two-case smoke test `WindowsClientSmokeTest` in `tests/UI.Tests`, which is an alarm rather than a substitute for this page: it starts the client on one application, opens a derived browse form and saves a row through a derived edit form, and it asserts nothing about how anything looks. The rest of `tests/UI.Tests` covers the pieces that can be asserted without a server and a screen.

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

Look for a caption cut off, controls overlapping, a dialog taller than the screen, and a grid whose columns no longer line up. **Then compare, rather than hunt**: put each screen beside the same screen at 100 % and ask whether the spacing, the pictures and the icons are in the same proportion to the text. That is the question the design-dot rule answers (`docs/architecture/frontend.md`), and the screens where it shows are the ones with a picture or an icon in them - `Sample.Components`' element forms, the error list, the connection form's alias list - and any form a site has customised with its own margins. An image or an icon that looks small for its surroundings, or a margin that looks tight, is a fixed size that was missed. One in particular: the **hint line in the status bar** at the bottom of a form - move the mouse over a control that has a hint and check the text is whole, not a sliver. It was clipped at 200 % until the review of `feat-windows-client-dpi-awareness`, and the status bar is the one piece of a form's chrome that does not size itself. Write down what you saw, per screen; a screenshot is worth keeping in a scratch folder outside the repository, but the words are the record. Two things are known and are not what you are looking for: three explanatory labels in the alias editor wrap to one line more than they have room for at every scaling (`bug-dialog-captions-drawn-for-the-old-font`), and the date lookup's calendar popup cuts the bottom of its calendar (`bug-calendar-popup-sized-from-a-stale-calendar`).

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
- If you allowed `DAEServer.exe` through the firewall, remove the rule.
