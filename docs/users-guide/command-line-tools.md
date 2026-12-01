# Command-Line Tools

`dataphor` is the command-line tool for hosting and managing Dataphor instances and for running D4 against one — against a server that is already running, or against an engine it starts inside itself. It is in the same folder as the server, beside `DAEServer.exe`.

**The older programs are unchanged.** `D4Runner.exe`, `DAEServer.exe`, `DAEService.exe` and `DAEConfigUtil.exe` keep their names, their switches and their behaviour, so an existing script, shortcut or service registration needs no change. `dataphor` is a new program beside them, and more commands will be added to it.

## Commands

```
dataphor d4 run  [<file>]   [--script <text>] [--output text|json] [connection options]
dataphor d4 eval  <expression>                [--output text|json] [connection options]

dataphor server run        [--instance <name>] [--logging on|off]
dataphor server install    [--instance <name>] [--image <path and arguments>]
dataphor server uninstall  [--instance <name>]
dataphor server start      [--instance <name>] [--timeout <seconds>]
dataphor server stop       [--instance <name>] [--timeout <seconds>]
dataphor server list                           [--output text|json]
```

`dataphor --help`, `dataphor d4 --help` and `dataphor d4 run --help` print the full syntax. `dataphor --version` prints the product version.

### `dataphor d4 run`

Runs a D4 script. The script is given exactly one of three ways:

- as a **file name**: `dataphor d4 run deploy.d4`
- as **text on the command line**: `dataphor d4 run --script "select Libraries;"`
- on **standard input**, by giving `-` as the file name: `type deploy.d4 | dataphor d4 run -`

Giving none of the three, or more than one, is an error. A script file is read the way `D4Runner.exe` reads one, so a file that worked there works here: a byte-order mark is detected rather than compiled, and a UTF-16 file is read as UTF-16. An empty script is not an error.

Each batch of the script is run in order, and each one's result is printed as it completes. A compile or run-time error ends the script.

### `dataphor d4 eval`

Evaluates one D4 expression and prints its value, with no status line around it:

```
> dataphor d4 eval "6 * 7"
42
```

Give the expression itself; a leading `select` is accepted and makes no difference, so an expression pasted out of Dataphoria's script editor works as it is. An expression that returns a table prints as a table, a list prints as a one-column table named `Elements`, and an expression with no value prints `<No Value>` — the same words Dataphoria's results pane shows (with `--output json` it is `null`).

## Connection options

The same switches on every `dataphor d4` command. The `dataphor server` commands act on an instance of this machine rather than connecting to one, and take `--instance` alone.

| Option | Meaning |
|---|---|
| `--alias <name>` | Connect through this entry of the machine's and the user's alias list. Used in preference to the four below, as `D4Runner.exe`'s `/AliasName` is |
| `--host <name>` | Host name or address of a server that is already running. Default `localhost` |
| `--instance <name>` | Instance name. Default `Dataphor` |
| `--port <n>` | Connect on this port and do not ask the listener where the instance is |
| `--user <name>` | User to log in as. Default `Admin`, the engine's built-in administrator |
| `--password <text>` | Password, in plain text |
| `--encrypted-password <text>` | Password in the already-encrypted form a saved alias and `D4Runner.exe`'s `/Password` carry. Not to be given with `--password` |
| `--in-process` | Start an engine inside this process instead of connecting to one |
| `--library-directory <path>` | With `--in-process`: a library directory of the engine to start. Repeatable |
| `--instance-directory <path>` | With `--in-process`: where that engine keeps its catalog and its logs |

With `--alias`, the user and the password saved with the alias are used unless `--user` or one of the password options is given as well.

### Running against a server

```
dataphor d4 run deploy.d4 --host appserver --instance Production --user Admin --password secret
```

With no `--port`, the client asks the machine named by `--host` where the instance is, through that machine's listener, exactly as any other Dataphor client does. Give `--port` to go straight to the instance's own port.

### Running against an engine in this process

```
dataphor d4 eval "Libraries over { Name }" --in-process --instance Scratch --library-directory D:\Scratch\Libraries --instance-directory D:\Scratch\Instance
```

With `--in-process` there is no server to connect to and no network: the tool builds the engine, starts it, runs the command and stops it again. It **opens no port and registers nothing on the machine.** It reads the machine's instance list to find `--instance` and never writes to it: where that instance is in the list, its settings are used, and where it is not, a default configuration is used with `--library-directory` and `--instance-directory` applied over it. `DATAPHOR_INSTANCE_DIRECTORY` redirects which list is read, as it does for every other Dataphor program.

Three things to know before using it:

- **Give both directories as absolute paths.** A relative `--library-directory` is resolved against the installation's `bin` folder and a relative `--instance-directory` against the machine's instance folder, not against the current directory — the engine resolves them, and every Dataphor program that starts one behaves the same way.
- **An engine writes into its library directory**: it creates a `General` folder there and may rewrite library descriptors. Point `--library-directory` at a copy, never at the installation's own `Libraries` folder.
- **Only one engine at a time per instance directory.** A second `dataphor --in-process` against the same `--instance-directory` fails to start, because the first still has the catalog store file open. The message names the directories it was given.

## Hosting and managing instances

`dataphor server` hosts an instance in a console window and manages the Windows services that run instances, so that neither the Service Configuration Utility nor the development environment is needed for either. Every command takes `--instance <name>`, and every one defaults to the instance named `Dataphor`, as every other Dataphor program does.

**Four of the six need an elevated session**: `install`, `uninstall`, `start` and `stop`. Run them from a command prompt started with *Run as administrator*. Without one, Windows refuses with *Access is denied* and the command exits 1; the tool does not try to guess beforehand whether the session is elevated, because the refusal itself is the reliable answer. `run` and `list` need no elevation.

### `dataphor server run`

Hosts the named instance in this console window, exactly as `DAEServer.exe -n <name>` does. Press Ctrl+C to stop it.

```
dataphor server run --instance Reporting
```

`--logging off` runs the instance without writing its log; the default is `on`. This is the one thing `DAEServer.exe` cannot be told. It matters in an elevated session, because a logging server also creates the Windows event-log source `Dataphor Server` and writes host messages to the Windows event log; with logging off it creates neither the source nor the instance's own `Log` folder.

### `dataphor server install` and `dataphor server uninstall`

Register and remove the Windows service for an instance — the service named `Alphora Dataphor (<instance>)`:

```
dataphor server install --instance Reporting
dataphor server uninstall --instance Reporting
```

`install` registers exactly what the installer, the Service Configuration Utility and `DAEService.exe -i` register: `DAEService.exe` from this program's own folder, with `-name "<instance>"`, started automatically, under the LocalSystem account. So it is interchangeable with those, and replacing an installation's files in place still needs no re-registration. `--image` registers a binary path and arguments of the caller's own instead, which is what an installer wants; quote a path that contains a space.

Registering a service that is already registered fails and changes nothing — remove it first if it is to be replaced. Removing a service that is not registered reports that and exits 1.

### `dataphor server start` and `dataphor server stop`

Start and stop the service, waiting for it to report itself started or stopped:

```
dataphor server start --instance Reporting
dataphor server stop --instance Reporting --timeout 120
```

The wait is 30 seconds unless `--timeout <seconds>` says otherwise. If it expires, the command exits 1 and says the wait expired — which is not the same as a failure to start: the service may well reach the state a moment later, and `dataphor server list` says whether it did. Starting a service that is already running, and stopping one that is already stopped, are **successes** that report that nothing was done, so a deployment script can run them unconditionally.

### `dataphor server list`

Lists the instances in this machine's instance list, with the state of each one's Windows service:

```
> dataphor server list
Dataphor
  port                  8061
  listens               yes
  listener port         (default)
  library directories   C:\Program Files\Alphora\Dataphor\Libraries
  instance directory    (default)
  catalog store class   (default)
  secure connection     not required
  secure listener       not required
  service               Alphora Dataphor (Dataphor): running
```

`(default)` means the instance leaves that setting empty; [Instance Configuration](dataphor-service.md#instance-configuration) says what each one then falls back to. The service state is `none` where no service is registered for the instance, `running` or `stopped`, one of `start-pending`, `stop-pending`, `pause-pending`, `continue-pending` or `paused` while it is in that state, and `unknown` where this account may not query the Windows service control manager at all — in which case the instances are still listed, because the instance list is a file the tool reads for itself.

A machine with no instance list at all has an **empty listing and exit code 0**, not an error. Listing the instances never creates anything: it does not create the instance folder, and it reaches no server.

Two of an instance's settings are deliberately left out of both output formats: `catalogstoreconnectionstring`, because it can carry a password and a listing is what an operator pastes into a support request, and `devicesettings`, which is a list of per-device property values and does not fit a field. The `secure connection` and `secure listener` fields report `requiresecureconnection` and `requiresecurelistenerconnection`, which nothing in the server acts on — they are listed because an instance whose log has told an operator to take one out is otherwise found only by reading the file by hand.

### Two surprises worth knowing

- **An instance name that is not in the list is created, not refused.** `dataphor server run`, and the server that `dataphor server start` starts, both **add** the named instance to this machine's instance list with a default configuration and save the file. That is what makes a first start produce a working instance with no configuration at all, and it is what every version of the Dataphor Server has done — but it also means a mistyped `--instance` leaves behind an unwanted entry on port 8061 whose library directory points at the installation's own `Libraries` folder, rather than reporting an unknown instance. Check with `dataphor server list` afterwards.
- **Removing a running service only marks it for deletion.** That is Windows' own behaviour: the registration goes when the last handle to the service closes, so until then the service is still there and still running. `dataphor server uninstall` says so when it finds the service was not stopped. Run `dataphor server stop` first.

`DATAPHOR_INSTANCE_DIRECTORY` redirects which instance list all six commands read, as it does for every other Dataphor program; see [Instance Configuration](dataphor-service.md#where-the-file-is).

## Machine-readable output

`--output json` writes **one JSON document on standard output and nothing else on standard output**. Errors and warnings still go to standard error.

### The instance listing

`dataphor server list --output json` writes one array, with an object per instance carrying the same fields the text listing shows. An empty instance list is an empty array.

```json
[
  { "name": "Dataphor", "portNumber": 8061, "shouldListen": true, "overrideListenerPortNumber": 0,
    "libraryDirectories": "C:\\Program Files\\Alphora\\Dataphor\\Libraries",
    "instanceDirectory": null, "catalogStoreClassName": null,
    "requireSecureConnection": false, "requireSecureListenerConnection": false,
    "serviceName": "Alphora Dataphor (Dataphor)", "serviceState": "running" }
]
```

A setting the instance leaves empty is `null` rather than an empty string, so that *not set* can be told from *set to nothing*; `overrideListenerPortNumber` is `0` for the standard listener port. `serviceState` carries the same words the text listing shows.

### A script result

```json
{
  "succeeded": false,
  "elapsedMilliseconds": 41.6,
  "batches": [
    { "index": 0, "kind": "statement", "elapsedMilliseconds": 12.1 },
    { "index": 1, "kind": "expression", "elapsedMilliseconds": 4.0,
      "columns": ["ID", "Name"], "rows": [["1", "John"], ["2", null]], "rowCount": 2 }
  ],
  "errors": [ { "batch": 2, "severity": "error", "message": "…", "cause": "…" } ]
}
```

- `succeeded` is what the exit code says: a script that raised only warnings succeeded.
- `batches` has one entry per batch the script reached, in order, each with its `index`, its `kind` (`statement` or `expression`) and how long it took. A batch that was prepared but not executed - because an earlier batch failed to compile - carries no result, and a batch the script never reached is not in the list at all.
- A batch whose result is a **table, row or list** carries `columns`, `rows` and `rowCount`. `columns` can be empty, and so can `rows`. A column with no value is `null`.
- A batch whose result is a **single value** carries `value` instead, which is `null` where the expression produced no value.
- `errors` has one entry per error and warning, with the batch it came from (`null` where the script never reached a batch), its `severity` (`error` or `warning`), its `message`, and `cause` where there is an underlying error under it.

**One object, unless the command never got as far as the script.** A failure before the script runs — a connection that could not be opened, an engine that would not start, a script file that is not there — is reported on standard error only, and standard output is then **empty**. So read the exit code first and parse standard output only for 0 and 1; do not treat an empty standard output as a parse failure.

**The values are text, not typed JSON.** Every value is the display form D4 produces for it — the same text the `text` output shows — so an integer arrives as `"1"` and not as `1`. Decide types from the expression, not from the document. (A D4-to-JSON type mapping exists in the `System.Internet` library, but a tool cannot rely on a server having that library registered, so it is not used here.) String values are escaped conservatively, so read them with a JSON parser rather than by eye.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | The command ran and succeeded. A script that raised only compiler warnings succeeded |
| 1 | The command ran and failed: a D4 compile or run-time error, a connection that could not be opened, a file that could not be read, a Windows service operation the service control manager refused, a wait that expired |
| 2 | The command line could not be understood |

**Read the exit code, not the streams,** to decide whether a command worked. Results are written to standard output and every error and warning to standard error, with one exception: where the command line itself is wrong, part of the explanation and the help text go to standard output and part to standard error. That is the argument parser's own behaviour and it is left as it is.

A mistyped option is a command-line error (code 2) and never anything else — it is not quietly taken as the name of a script file. So is a combination that cannot mean what it says: both password options at once, a script given two ways, `--in-process` beside `--host`, `--port` or `--alias`, a `--logging` that is neither `on` nor `off`, or a `--timeout` of zero or less.
