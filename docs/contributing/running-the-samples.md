# Running the samples

How to put a Dataphor form on screen: build the tree, start a server out of process, register the sample libraries, and run the Windows client against them. Written for someone who has just cloned the repository and has never started this system.

Everything here is by hand. There is no automated test that opens a window and clicks it, and this page is what a person follows instead; `tests/UI.Tests` covers the pieces that can be asserted without a server and a screen. The companion record of what each pass saw is the [node type checklist](node-type-checklist.md).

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
```

The first command has to come first, and `Frontend` has to be in it. A catalog built from nothing has no `Applications` table variable, because that table variable and every operator the second command uses belong to the `Frontend` library; a client pointed at a server without it fails at `Unknown identifier "Applications"`.

The second command runs [`SetupSampleComponents.d4`](../../tests/libraries/TestFramework.Controls/Documents/SetupSampleComponents.d4), which registers `Sample.Components`, creates the generators three of its forms need, runs the library's own `Sample02CreateApplication` script and adds one application per top-level form. The script lives in a test library rather than in the sample because `Sample.Components` ships no `Register` document, and a sample library is not edited to grow one.

Both commands are once per instance: each registers libraries and inserts rows, so a second run fails on what the first one already did (`RegisterLibrary` first of all). If a run stops part way, start over from an empty instance rather than repeating a command — stop the server, delete `C:\DataphorRun\Instances\SampleRun`, and start again at step 4.

### 6. Create the alias

The client reaches a server through a named alias, and the alias list is per-machine and per-user state that lives outside the repository. There is no command-line way to add one yet (`test-ui-smoke` adds an override for the automated smoke test). Start the client with no arguments and it shows the connect form:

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

This is the one step that needs a person at the keyboard, and it is the step an unattended run trips on. Until `test-ui-smoke` adds the override, the way to create the alias without the form is to call the same API the form's Accept button calls — `AliasManager.LoadConfiguration`, add a `ConnectionAlias` with its `Name`, `InstanceName` and `HostName`, then `AliasManager.SaveConfiguration` — from a throwaway `net10.0` program that references `Alphora.Dataphor.DAE.Client.dll` out of the copy's `bin\`. It writes the same two files. Once the alias exists it is reusable, so this is a once-per-machine cost.

### 7. Start a sample

```
C:\DataphorRun\bin\WindowsClient.exe -alias SampleRun -application Sample03
```

With both arguments the client goes straight to the application's start form, skipping the connect form and the application list. With `-alias` alone it asks which application. The application IDs the setup script creates are `Samples` (an index of every sample) and `Sample01`, `Sample02`, `Sample03`, `Sample04`, `Sample05`, `Sample06`, `Sample07`, `Sample08`, `Sample09`, `Sample10`, `Sample11STH` and `Sample11MTH`.

## What each sample needs

`Sample.Components` is the element showcase and the cheapest thing to run: each of its forms builds its own session table in its source's `beginscript`, so the library needs no device, no data and no registration script.

| Library | Needs | In scope |
|---|---|---|
| `Sample.Components` | Nothing beyond the two commands above | Yes — this page's subject |
| `Sample.Rental` | Its own `SimpleDevice`, created by its scripts, and registration in a particular order | `35.1-ui-samples-run-applications` |
| `Sample.DetailAdd`, `Sample.Forms` | Ordinary tables on the default memory device | `35.1-ui-samples-run-applications` |
| `Sample.Forum`, `Sample.Pubs`, `Sample.Shipping` | A live SQL Server; each names a server of its own | No — out of scope for a by-hand run |
| `Sample.Common`, `Sample.Demo`, `Sample.IssueTracker`, `Sample.ScriptAction`, `Sample.SendEmail` | Not surveyed | No |

## When something goes wrong

**Read the client's own error list first.** A form that opens with a warning triangle at the right of its status bar has errors behind it; click the triangle and a window lists each one with its server-side stack. That list is where a failed `beginscript` shows up, and it is the difference between "the grid is empty" and knowing why.

**A failure before any form appears** arrives as the client's exception dialog — a red cross, the message, the server-side stack, and a `<< Details` button. That dialog is the product working; copy its text into whatever you are writing up.

**A defect may be in the server rather than the client.** Everything a form does, it does through D4. Before blaming a control, run the same thing through `D4Runner` against the same instance: if it fails there too, the client is not where to look.

## Cleaning up

Nothing of this run is inside the repository, and `git status` should be clean when you are done. To put the machine back as it was:

- Stop the server with Ctrl+C.
- Delete the scratch folder (`C:\DataphorRun`), which takes the instance list, the catalog, the written-to library folders and the downloaded help file with it.
- Delete `%APPDATA%\Alphora\Dataphor\4\Aliases.config` and `%ProgramData%\Alphora\Dataphor\4\Aliases.config` if you do not want the alias to persist.
- If you allowed `DAEServer.exe` through the firewall, remove the rule.
