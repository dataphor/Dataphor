# Command-Line Tools

`dataphor` is the command-line tool for hosting and managing Dataphor instances, for running D4 against one, for rebuilding, exporting and checking an instance's catalog, and for listing, registering, checking and running the libraries an application ships in — against a server that is already running, or against an engine it starts inside itself. It is in the same folder as the server, beside `DAEServer.exe`.

**The older programs are unchanged.** `D4Runner.exe`, `DAEServer.exe`, `DAEService.exe` and `DAEConfigUtil.exe` keep their names, their switches and their behaviour, so an existing script, shortcut or service registration needs no change. `dataphor` is a new program beside them, and more commands will be added to it.

## Commands

```
dataphor d4 run  [<file>]   [--script <text>] [--output text|json] [connection options]
dataphor d4 eval  <expression>                [--output text|json] [connection options]
dataphor d4 repl                              [--output text|json] [connection options]

dataphor server run                [--instance <name>] [--logging on|off] [--admin-password <text> | --no-admin-password]
dataphor server install            [--instance <name>] [--image <path and arguments>]
dataphor server uninstall          [--instance <name>]
dataphor server start              [--instance <name>] [--timeout <seconds>]
dataphor server stop               [--instance <name>] [--timeout <seconds>]
dataphor server list                                   [--output text|json]
dataphor server set-admin-password [--admin-password <text>] [connection options]

dataphor catalog rebuild  [--fresh [--yes]] [--register <library>…] [--script <file>…] [--stop-on-error] [connection options]
dataphor catalog export   [--library <name> | --server-state [--include-secrets]] [--output-file <path>]  [connection options]
dataphor catalog verify                                        [--output text|json]                       [connection options]

dataphor library list                            [--available]  [--output text|json]                      [connection options]
dataphor library register  <name>…               [--no-reconciliation]                                    [connection options]
dataphor library validate  --library-directory <path>… [<name>…]
dataphor library test      <name> [--document <name>…] [--timeout <seconds>] [--isolate] [--output text|json] [connection options]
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

### `dataphor d4 repl`

An interactive D4 prompt: type a statement, see its result, type another. The session and the process are opened once and used for every submission, so a table created at one prompt is there at the next and a transaction begun at one is still open at the next.

```
> dataphor d4 repl --in-process --instance Scratch --library-directory D:\Scratch\Libraries --instance-directory D:\Scratch\Instance
Dataphor D4 prompt on Scratch@this process. Type \h for the list of prompt commands.
A submission ends at a semicolon outside a string or a comment; an empty line submits what is there.
dataphor (Scratch@this process) 1> select 6 * 7;
42
Statement executed successfully
dataphor (Scratch@this process) 2> create table T { I : Integer, key { I } };
Statement executed successfully
dataphor (Scratch@this process) 3> \q
```

The prompt names the instance and where it is, because the first mistake at a prompt like this is typing into the wrong server.

**When a submission runs.** A submission ends at a **semicolon that is not inside a string constant or a comment** - the prompt reads what has been typed with the engine's own lexer rather than looking at the last character, so a pasted script with `'a;b'` or `/* ; */` in it is not cut in half. Until that semicolon arrives the prompt reads another line, under a shorter `...>` prompt. **An empty line submits what has been typed as it stands**, which is the way out if the rule ever gets a buffer wrong. A submission that is only whitespace or only a comment runs nothing and prints nothing.

A **D4 error prints and the prompt comes back**, with the session and the process still open: an error ends a submission and never the session. The prompt exits 0 when it ended normally, whatever a submission did along the way.

**Prompt commands** begin with a backslash, so that they cannot collide with D4:

| Command | Meaning |
|---|---|
| `\q` | Leave. Ctrl+Z then Enter does the same |
| `\h` | The list of commands, the editing keys and the two notes below |
| `\c` | Discard the lines typed since the last submission |
| `\o text`, `\o json` | Change the output format for the rest of the session. With `json` each submission is one JSON object on its own line |

**Editing and history.** Backspace, Delete, Left, Right, Home and End edit the line; Escape clears it; Ctrl+C abandons it and the buffer under it; Up and Down recall what was submitted earlier in this session. A recalled submission of several lines is shown and loaded as the buffer being built rather than as a line to edit, because several lines cannot be edited as one console line. A line longer than the window is wide wraps onto the next row, and editing it from there redraws only the last row, so the rows above it are left showing what was typed before.

**Nothing you type is written to disk.** The history lives in the running program alone and no file is written, because a file holding what was typed at a D4 prompt would hold `create user ... with password ...` with it. So there is no history to recall from an earlier session, and that is deliberate.

**A running statement cannot be interrupted.** Ctrl+C at the prompt clears the line, but Ctrl+C **during** a statement ends the program - cleanly: an open transaction is rolled back and an engine started with `--in-process` is stopped, but the statement itself is not stopped first. Leaving with a transaction open rolls it back as well, and the prompt says so on standard error on the way out. Leaving with lines typed but not yet submitted - with `\q`, or with Ctrl+Z - discards them, and says that too.

**With standard input redirected** there is no keyboard to read, so the prompt reads whole lines with no editing, no history, no prompt text and no banner. That is what makes a piped script work, and what keeps its output readable by another program - standard output carries the submissions' results and nothing else, the two notices above going to standard error. A redirected script's last statement needs no terminating semicolon, as a script given to `dataphor d4 run` does not:

```
echo select 6 * 7; | dataphor d4 repl --host appserver --instance Production
```

A piped session still exits 0 whatever its submissions did, so a script whose result has to decide something - a deployment step, a build - belongs in `dataphor d4 run -`, which reads the same script from standard input and exits non-zero on the first error.

## Connection options

The same switches on every `dataphor d4`, `dataphor catalog` and `dataphor library` command, with two exceptions. Most of the `dataphor server` commands act on an instance of this machine rather than connecting to one, and take `--instance` alone — `dataphor server set-admin-password` is the one of them that reaches a server, and it takes the whole set; `dataphor library validate` reaches no server at all and takes `--library-directory` instead (see [Libraries](#libraries)).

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

`dataphor server` hosts an instance in a console window, manages the Windows services that run instances and sets an instance's administrator password, so that neither the Service Configuration Utility nor the development environment is needed for any of them. Every command takes `--instance <name>`, and every one defaults to the instance named `Dataphor`, as every other Dataphor program does.

**Four of the seven need an elevated session**: `install`, `uninstall`, `start` and `stop`. Run them from a command prompt started with *Run as administrator*. Without one, Windows refuses with *Access is denied* and the command exits 1; the tool does not try to guess beforehand whether the session is elevated, because the refusal itself is the reliable answer. `run`, `list` and `set-admin-password` need no elevation.

### `dataphor server run`

Hosts the named instance in this console window, exactly as `DAEServer.exe -n <name>` does. Press Ctrl+C to stop it.

```
dataphor server run --instance Reporting
```

`--logging off` runs the instance without writing its log; the default is `on`. It matters in an elevated session, because a logging server also creates the Windows event-log source `Dataphor Server` and writes host messages to the Windows event log; with logging off it creates neither the source nor the instance's own `Log` folder. Left out, the switch takes its answer from the environment variable `DATAPHOR_SERVER_LOGGING`, which is how `DAEServer.exe` and `DAEService.exe` are told the same thing (see [Installing Multiple Instances](dataphor-service.md#installing-multiple-instances)); given, the switch wins over the variable.

**It offers a password for a new instance's `Admin` account.** An instance name that is not in this machine's instance list is created by this command, as [Two surprises worth knowing](#two-surprises-worth-knowing) describes — and that is the one moment at which the built-in administrator's password can be chosen, because it is the start that creates the instance's catalog that puts a password on the account it creates. So where the name is not in the list and there is a console to ask at, `run` asks for a password and asks again to confirm, before it builds anything. Nothing is echoed, not even asterisks. Three mismatched confirmations and the command exits 1 having created nothing; pressing Enter twice creates the instance with no password, which it says in a line naming `dataphor server set-admin-password` as the way to set one later.

Give `--admin-password <text>` to supply it instead of being asked, or `--no-admin-password` to create the instance with none and be asked nothing; the two together are an error, and so is `--admin-password` with no value after it, because a deployment whose `%ADMIN_PASSWORD%` was never set would otherwise quietly create a blank-administrator instance. A password on a command line is visible in process listings and in that shell's history, so the prompt is the route for a person and the switch the one for a script that already holds the password securely.

**No question is asked** where standard input is redirected, where either switch was given, or where the instance name is already in the list — so `dataphor server run` under a scheduler, a build step or `start /b` never blocks on a question nobody can answer. Two consequences worth knowing. An instance that is in the list but whose catalog has never been created is created with no password and warns about it, because only the engine knows whether a start is a first run and nothing can ask it beforehand. And a password supplied to a start that creates no catalog is not applied at all: an instance keeps the administrator password it has, and that start says so in its log. `dataphor server set-admin-password` is the answer in both cases.

### `dataphor server install` and `dataphor server uninstall`

Register and remove the Windows service for an instance — the service named `Alphora Dataphor (<instance>)`:

```
dataphor server install --instance Reporting
dataphor server uninstall --instance Reporting
```

`install` registers exactly what the installer, the Service Configuration Utility and `DAEService.exe -i` register: `DAEService.exe` from this program's own folder, with `-name "<instance>"`, started automatically, under the LocalSystem account. So it is interchangeable with those, and replacing an installation's files in place still needs no re-registration. `--image` registers a binary path and arguments of the caller's own instead, which is what an installer wants; quote a path that contains a space.

Registering a service that is already registered fails and changes nothing — remove it first if it is to be replaced. Removing a service that is not registered reports that and exits 1.

`install` takes no administrator-password switch, and could not honour one: it registers a service and creates no catalog, so it is the service's **first start** that creates the instance — with a blank `Admin` password, because nothing on that path can ask anybody for one. Run `dataphor server set-admin-password` once the service has started for the first time.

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
  port                    8061
  listens                 yes
  listener port           (default)
  library directories     C:\Program Files\Alphora\Dataphor 4\Libraries
  instance directory      (default)
  catalog store class     (default)
  secure connection       not required
  secure listener         not required
  secure transport        no
  certificate store       LocalMachine\My
  certificate thumbprint  (default)
  certificate subject     (default)
  service                 Alphora Dataphor (Dataphor): running
```

`(default)` means the instance leaves that setting empty; [Instance Configuration](dataphor-service.md#instance-configuration) says what each one then falls back to. The service state is `none` where no service is registered for the instance, `running` or `stopped`, one of `start-pending`, `stop-pending`, `pause-pending`, `continue-pending` or `paused` while it is in that state, and `unknown` where this account may not query the Windows service control manager at all — in which case the instances are still listed, because the instance list is a file the tool reads for itself.

A machine with no instance list at all has an **empty listing and exit code 0**, not an error. Listing the instances never creates anything: it does not create the instance folder, and it reaches no server.

Two of an instance's settings are deliberately left out of both output formats: `catalogstoreconnectionstring`, because it can carry a password and a listing is what an operator pastes into a support request, and `devicesettings`, which is a list of per-device property values and does not fit a field. Everything else is here, including the four settings that say which certificate an instance encrypting its connections serves with — an operator reads this listing exactly when a server has refused to start over its certificate, and none of the four carries a secret. The `secure connection` and `secure listener` fields report `requiresecureconnection` and `requiresecurelistenerconnection`, which nothing in the server acts on yet; `secure transport` reports `securetransport`, which is the setting that actually encrypts. [Instance Configuration](dataphor-service.md#instance-configuration) describes all of them.

### `dataphor server set-admin-password`

Sets the password of an instance's `Admin` account — the built-in administrator, which is created with every right and from which no right can be revoked:

```
dataphor server set-admin-password --instance Reporting
New password for Admin:
Confirm it:
The password of the Admin account of Reporting@localhost was set. Sessions already open are not affected.
```

This is how an instance that **already exists** is given one, and most instances need it: only `dataphor server run` can offer a password as it creates an instance, so an instance created any other way — the Windows service's first start above all, which is what the installer registers — starts life with a blank administrator password and warns about it in its log at every start (see [the security posture](security-posture.md#the-built-in-admin-account-is-created-with-no-password)).

It takes the [connection options](#connection-options), as every `dataphor catalog` and `dataphor library` command does, so it works against a server that is already running or against an engine it starts inside itself:

```
dataphor server set-admin-password --host appserver --instance Production --user Admin --password "the current one"
dataphor server set-admin-password --in-process --instance Reporting
```

Four things to know:

- **It asks, twice, and echoes nothing.** `--admin-password <text>` supplies the password instead, for a script; as with `run`, a password on a command line is visible in process listings and in that shell's history. With standard input redirected and no switch the command is refused with exit code 2 rather than hanging at a prompt nobody can answer.
- **An empty password is refused.** This command exists to set one, and clearing the administrator's password is not something to be done by pressing Enter twice. Use `SetPassword('Admin', '')` against the instance if that is genuinely wanted.
- **The password is passed to the server as a parameter**, never written into the text of a statement, so it cannot reach a log that records statements and a password containing an apostrophe needs nothing done to it.
- **Who may run it.** It needs no elevated session, but it does need to log in as an account the engine lets set `Admin`'s password, which in practice means `Admin` itself. On an instance whose administrator password has been lost there is no way in: the remedy is the one an instance whose catalog is a file always has, which is to rebuild the catalog (see [`dataphor catalog rebuild`](#dataphor-catalog-rebuild)).

### Two surprises worth knowing

- **An instance name that is not in the list is created, not refused.** `dataphor server run`, and the server that `dataphor server start` starts, both **add** the named instance to this machine's instance list with a default configuration and save the file. That is what makes a first start produce a working instance with no configuration at all, and it is what every version of the Dataphor Server has done — but it also means a mistyped `--instance` leaves behind an unwanted entry on port 8061 whose library directory points at the installation's own `Libraries` folder, rather than reporting an unknown instance. Check with `dataphor server list` afterwards. It is also what `dataphor server run` keys its administrator-password prompt on: a name that is not in the list is about to become an instance, so that is when it asks (see [`dataphor server run`](#dataphor-server-run)).
- **Removing a running service only marks it for deletion.** That is Windows' own behaviour: the registration goes when the last handle to the service closes, so until then the service is still there and still running. `dataphor server uninstall` says so when it finds the service was not stopped. Run `dataphor server stop` first.

`DATAPHOR_INSTANCE_DIRECTORY` redirects which instance list these commands read, as it does for every other Dataphor program; see [Instance Configuration](dataphor-service.md#where-the-file-is).

## Rebuilding, exporting and checking a catalog

Dataphor 4.0 does not convert a 3.x catalog. A deployment **rebuilds** its catalog from its own scripts — the libraries it registers and the D4 that creates its roles, rights, users, device users, tables and views — which is the same thing an installation has always done as routine maintenance. `dataphor catalog` is that workflow from a command line: `rebuild` runs it, `export` writes parts of a catalog back out as D4, and `verify` asks the server for every object it holds so that one that no longer loads is found now rather than when a user opens a form.

### `dataphor catalog rebuild`

Registers the libraries an application needs and runs its scripts against an instance's catalog, in the order given:

```
dataphor catalog rebuild --in-process --instance Production ^
  --library-directory D:\Deploy\Libraries --instance-directory D:\Deploy\Instance ^
  --fresh --yes ^
  --register MyApplication ^
  --script D:\Deploy\Scripts\security.d4 ^
  --script D:\Deploy\Scripts\schema.d4 ^
  --script D:\Deploy\Scripts\views.d4
```

Each step is reported as it finishes, with how long it took:

```
--fresh will delete the catalog store of instance "Production": "D:\Deploy\Instance\Catalog\DAECatalog.sqlite".
Deleted DAECatalog.sqlite.
Registered library "MyApplication" (1203 ms).
Current library set back to "General" for the scripts; registering a library leaves it set to that library.
Ran "D:\Deploy\Scripts\security.d4" (84 ms).
Ran "D:\Deploy\Scripts\schema.d4" (1420 ms).
Ran "D:\Deploy\Scripts\views.d4" (260 ms).
Rebuild finished: 1 libraries registered, 3 scripts ran.
```

Six things decide what a rebuild does.

- **`--register <library>`, repeatable.** The server registers a library's requisites for it, so naming the application's top library is normally enough. A library that is already registered is reported as a step that **did nothing**, which is what an operator re-running a rebuild needs to see. A library the server cannot find stops the run before any script is run, and the message names the library directories that were searched.
- **`--script <file>`, repeatable.** Each file is run as one D4 script, exactly as `dataphor d4 run` would run it: a byte-order mark is detected rather than compiled, and an empty file is a success with nothing in it. **Every file is read before anything else happens** — before a library is registered and before `--fresh` deletes anything — so a mistyped file name stops the run rather than leaving the instance half rebuilt.
- **Where a script's objects go.** Registering a library leaves the connection's **current library** set to that library, so without care `--register MyApp --script tables.d4` would create the tables in `MyApp` and the same `--script tables.d4` on its own would create them in `General`. A rebuild has to be reproducible, so it puts the current library back after the registrations and says so; every script then runs with the current library the connection started with, normally `General`. A script that must create objects somewhere else says `SetLibrary('<name>')` itself — and that, being the operator's own doing, still carries to the scripts after it, exactly as it does across one connection in the development environment.
- **`--fresh` deletes the instance's catalog, which destroys every object, user, role, right and device user in it.** See the warning below.
- **`--stop-on-error`** stops at the first script that fails. Without it every script is run and the command then exits 1, because a rebuild script set is usually independent enough that an operator wants the whole list of failures. A library that could not be registered always stops the run, because the scripts after it would all fail for the same reason.
- **Where it runs.** The connection options above apply, so a rebuild can run against a server that is already running. In practice it runs with `--in-process` against a stopped deployment, which is also the only shape `--fresh` works in.

#### `--fresh` destroys the catalog

`--fresh` deletes the instance's catalog store file — the catalog itself, and with it every user, role, right and device user, which live only in that file and in no script unless the application's own scripts create them. There is no undo. The command prints the exact path before it deletes anything; read it.

The confirmation depends on where standard input comes from. At a console the command asks, and only the word `yes` goes ahead. In a script — anywhere standard input is redirected — there is nobody to ask, so the command is refused unless `--yes` is given.

Three refusals are worth knowing:

- `--fresh` **needs `--in-process`**, because it deletes a file on this machine. To rebuild an instance that is being served, stop its server (or its service) first and run the rebuild with `--in-process`.
- `--fresh` **only works where the catalog is a file**, which is the default SQLite store. The SQL Server and PostgreSQL stores keep the catalog in a database on a server, where emptying it means dropping tables on that server; the command says so and exits 2. Empty that database by hand, or point the instance at a fresh one, and run the rebuild without `--fresh`.
- A catalog store **that is still open cannot be deleted**. If a server is running on the instance the command says so and names the file; stop it first.

#### Two things to do around a rebuild

- **Point `--library-directory` at a copy of the library folders, never at the installation's own `Libraries`.** A running server writes into its library directory: it creates a `General` folder there and may rewrite library descriptors. This is true of every Dataphor program that starts a server, and a rebuild starts one.
- **Clients must reconnect afterwards.** A rebuilt catalog numbers its objects again from the beginning, so a client that was connected across the rebuild is holding a cached catalog whose object identifiers now mean something else. Restart the Windows client, the development environment and any application that was connected.

Rebuild scripts that create users and device users carry passwords, so treat a rebuild script set that creates users as a secret. `rebuild` only runs the scripts, so how a password is stored applies to a rebuild unchanged, and in 4.0 that means three different things in one script set. **A rebuild in place** - the same instance, its catalog rebuilt from its own scripts - needs nothing special, provided the instance directory still holds the `SecretKey.dat` file beside its catalog (see [the stored passwords](security-posture.md#stored-back-end-passwords-are-recoverable-and-a-devices-own-is-in-the-clear)). **A rebuild on another machine** is different: a script exported there carries each account's password as a hash, which replays anywhere, and each device user's and server link user's sealed under the key of the instance it came from, which the new machine refuses with a message naming that instance. Export the state script with `--include-secrets` to get the device users' passwords in a form the new machine accepts, and recreate each server link user there by hand with `CreateServerLinkUser('<user>', Name('<link>'), '<server user>', '<the password>')` - a link's users are written inside its own `create server` statement, so they come out with `--library` for the library the link belongs to, which has no such switch. A device's own password is in the clear in every script either way. **A script set from 3.1** replays no password at all: the stored forms it carries were encrypted with a key built into that release and 4.0 refuses them, so re-export the scripts from a 4.0 instance, or set each password again after the rebuild.

### `dataphor catalog export`

Writes part of a catalog as D4, in the form `dataphor catalog rebuild` runs. There are three selections and they are alternatives; giving two of them is an error.

```
dataphor catalog export --host appserver --instance Production --output-file D:\Deploy\libraries.d4
dataphor catalog export --host appserver --instance Production --library General --output-file D:\Deploy\general.d4
dataphor catalog export --host appserver --instance Production --server-state --output-file D:\Deploy\state.d4
```

**With no selection** it writes a `LoadLibrary` statement for each library the server has registered, and nothing else:

```
LoadLibrary('SimpleDevice');
LoadLibrary('Frontend');
LoadLibrary('General');
LoadLibrary('MyApplication');
```

That is what recreates a catalog whose objects all come from libraries, because registering a library runs the library's own `Register.d4`, which creates its objects — restating them here would create everything twice. **So this selection says nothing about the objects created outside a library's registration**, which for a rebuilt catalog is most of what an application's own scripts made: by default those go into `General` (see *Where a script's objects go* above). Do not mistake this file for a backup of the catalog.

**`--library <name>`** writes one registered library's objects as they are now — its tables, views, roles, operators and the rights on them. This is the selection that carries an application's own objects, and `--library General` is how to get the ones a rebuild's scripts created. A library the server has not registered is an error, not an empty file: `export` never writes an empty script and calls it a success. Nor does it take a selection given nothing - `--library ""`, which is what a deployment script whose variable was not set passes - as a request for the default; that is a command-line error (code 2).

**`--server-state`** writes the server's own state: its settings, its device settings, and its users, roles, rights and device users — the things that live only in the catalog store and in no library.

**`--include-secrets`**, which only `--server-state` takes, writes the back-end passwords the server can recover in the clear instead of in the form its own key sealed them into. This is what a rebuild on a **different** machine needs: a sealed value is refused by any other instance, so without it the device users come back with no working password. It covers a device user's password and nothing else. An account's own password is a one-way hash, which cannot be put in the clear and does not need to be — it already replays anywhere. A device's own password is in the script with or without the switch, being part of the `create device` statement rather than a stored secret. And a server link user's password is written inside the link's own `create server` statement, so it comes out with the `--library` export of the library the link belongs to rather than with this selection, and is not covered at all; recreate those link users by hand on the machine being rebuilt onto. The command warns on standard error, naming the file it wrote, because that file holds working credentials for every back end the server federates — keep it out of a repository or a share, and delete it when the rebuild is done.

A complete picture of a catalog is therefore the no-selection export, plus one `--library` export per registered library, plus `--server-state`. `dataphor d4 eval "LoadedLibraries"` lists the libraries to ask for.

With no `--output-file` the script goes to standard output. With one, the directory is created if it is not there and an existing file is replaced, both without asking, because this verb is for scripts; the command says which it did. Either way the script is **UTF-8 with no byte-order mark and the line endings the server emitted**, so it reads correctly in the development environment and can be fed straight back to `dataphor catalog rebuild --script`. The two routes write the same bytes, so `dataphor catalog export --library General > general.d4` is as good as `--output-file general.d4`.

`export` takes no `--output`: its result is one D4 script rather than a table, so there is nothing for a `text`-or-`json` choice to decide. Giving it is an error that says so.

### `dataphor catalog verify`

Asks the server for every object in its catalog and reports the ones that could not be loaded:

```
> dataphor catalog verify --host appserver --instance Production
Checked 250 of 4318 objects.
…
MyApplication.OrderSummary (library MyApplication, object 3471)
  Runtime error: Errors occurred while attempting to deserialize catalog object id (3471).
    caused by: Object "MyApplication.Customer" not found.

Checked 4318 objects in 19204 ms: 1 could not be loaded.
```

This is worth running after a rebuild, after a library upgrade and before handing an installation over. **A server that starts proves almost nothing about the objects in its catalog**: the catalog is loaded a piece at a time, as something asks for each object, so an object whose stored definition is damaged or whose dependency has gone is discovered only when a user opens the form that uses it. `verify` asks for all of them, collects every failure instead of stopping at the first, and exits 0 when every object loaded and 1 when any did not.

**Run it as an administrator.** The engine's rights checks apply: an account that may not read the catalog at all is refused with the name of the right it is missing, and an account that may read the catalog but not every object in it reports those objects as failures, which they are not.

## Libraries

A **library** is the unit a Dataphor application ships in: a folder `<Name>\` holding a descriptor `<Name>.d4l`, a `Documents\` folder of D4 scripts and form documents, optionally an `Upgrades\` folder, and optionally a compiled assembly. Registering a library with an instance runs that library's own registration script and loads its assemblies — so an application *is* its libraries, and these four commands are what a deployment reaches for.

```
dataphor library list      --in-process --instance Production --library-directory D:\Deploy\Libraries --instance-directory D:\Deploy\Instance
dataphor library register  MyApplication --host appserver --instance Production
dataphor library validate  --library-directory D:\Deploy\Libraries MyApplication
dataphor library test      MyApplication.Tests --in-process --isolate --library-directory D:\Deploy\Libraries --instance-directory D:\Deploy\Instance
```

**The library's name is its folder's name.** A server looks in each of its library directories for a folder `<Name>` holding a descriptor `<Name>.d4l`; a folder whose descriptor is named anything else is not a library at all, and the name the descriptor declares inside itself is ignored. So `AcmeApp-v2\AcmeApp-v2.d4l` is the library `AcmeApp-v2`, however much it looks like a copy of `AcmeApp`. This is the single most common way a deployment ends up with an application that is not installed, and `validate` reports it.

### `dataphor library list`

Lists the libraries of an instance: each one the server has available, whether it is registered, the version the descriptor on disk carries, and the version the library was registered at.

```
> dataphor library list --host appserver --instance Production
Library        Registered  On disk  Registered at  Default device
Frontend       yes         3.0.0.0  3.0.0.0
General        yes         *        *
MyApplication  no          2.3.1
System         yes         4.0.0.0  4.0.0.0        System.Temp
4 libraries: 3 registered, 1 available and not registered.
```

Two of those rows are worth knowing by sight. A library that is **available and not registered** is what a deployment that stopped half way leaves behind: the files are there and the application is not installed. A library whose **two versions differ** has been upgraded on disk and not in the catalog, which is what `UpgradeLibrary` is for; the summary line counts those as well. A library that is registered and has no version on disk is one whose folder has been moved or deleted since it was registered.

A library the server could not load is reported under the listing with the reason the server recorded for it (the server marks such a library *suspect* and refuses to register it until it loads).

**`--available` asks no server.** It reads the library directories on this machine instead — the ones `--library-directory` names, or the ones the instance's own entry in the machine's instance list is configured with — and prints what is sitting in them with no opinion about what is registered, because nothing was asked. It starts no engine, opens no connection and **writes nothing**: no catalog, no instance folder, and nothing in the library directories themselves. That makes it the one safe way to look at an installation's library folders without a server touching them. Giving `--host`, `--port` or `--alias` with it is an error rather than being ignored, and so is giving `--in-process` or `--instance-directory`: both of those configure an engine, and `--available` starts none.

### `dataphor library register`

Registers libraries with an instance, in the order given:

```
> dataphor library register MyApplication --host appserver --instance Production
Registered library "MyApplication" at version 2.3.1 (1203 ms).
The library is registered.
```

The server registers a library's requisites for it, so naming the application's top library is normally enough. A library that is already registered is reported as a step that did nothing. `--no-reconciliation` registers without reconciling the library's devices against the databases behind them, which is `RegisterLibrary(<name>, false)` in D4; the default reconciles, as the development environment does.

**Each registration is read back out of the catalog and the version now registered is reported.** That is deliberate: the report is evidence that the registration happened, not just that the command did not fail. A library that is still not registered afterwards is a failure (exit 1) naming the library, even if nothing raised an error — a deployment must not finish cleanly with the application not installed.

A library that could not be registered stops the run, and the message says how many of the names were done, because the names after it are usually the ones that needed it.

### `dataphor library validate`

Checks library folders **on disk**, before a server is given them. It reaches no server and starts no engine, so it takes `--library-directory` (repeatable) rather than the connection options, and can be run on a build machine against a folder that is about to be shipped:

```
> dataphor library validate --library-directory D:\Deploy\Libraries MyApplication
MyApplication: 2 problems (D:\Deploy\Libraries\MyApplication)
  The descriptor lists the file "MyApplication.dll", which is not there (looked for "D:\Deploy\Libraries\MyApplication\MyApplication.dll").
  It requires the library "Frontend", which none of the library directories holds. The directories searched were "D:\Deploy\Libraries".
1 library checked: 0 passed, 1 with problems.
```

With no names it checks every library it finds in the directories. It reports **every** problem it finds rather than the first, with the library and the file named, and exits 0 only when every library checked passed. Six things are checked for each library:

- The folder holds `<Name>\<Name>.d4l`. Where a folder of that name is there but holds a descriptor under another name, the report says which name that folder actually declares — see *The library's name is its folder's name* above.
- The descriptor parses. It is read with the same deserializer the server reads it with, so a descriptor this accepts is one the server will accept; one it cannot read is reported with the file named and the reader's own message.
- Every file the descriptor lists is in the library folder. This is the check that turns a registration-time *file not found* — which stops an application from registering at all — into something a deployment is told before it starts.
- Every library the descriptor requires is in one of the `--library-directory` paths, at a version the requisite accepts. The version test is the engine's own, so this accepts exactly what a registration would.
- Every `.d4` document in the library's `Documents\` folder carries a name a server will list it under. A document's name is its file name without the extension, and a server only lists one whose name is a D4 identifier — letters, digits and underscores, beginning with a letter or an underscore — or dotted parts each of which is one. So `my-script.d4` is a file no server ever offers as a document: nothing can run it, and `dataphor library test` cannot even report it as skipped, because against a server in another process it never sees the file. This is where that is reported.
- Every `.d4` document in the library's `Documents\` folder parses with the D4 parser.

**Parsing is not compiling.** A library that passes `validate` can still fail to register: what a registration script *does* — creating tables, references, devices, operators — needs a catalog to do it against, and nothing here has one. Read a clean `validate` as *these files are the shape a library has*, not as *this will register*. Run `dataphor library register` against a scratch instance, and `dataphor catalog verify` after it, for that.

Two directory shapes worth knowing: a `--library-directory` that is not there, or is a file, is reported and does not stop the rest of the check; and two directories holding a library of the same name is reported, because a server given both cannot be told which one is meant.

### `dataphor library test`

Runs a library's D4 documents, one at a time, and reports which of them raised an error:

```
> dataphor library test MyApplication.Tests --in-process --instance Scratch ^
    --library-directory D:\Deploy\Libraries --instance-directory D:\Scratch\Instance
Running 3 documents of library "MyApplication.Tests" against one server, one process per document.
  PASS  CustomerRules (124 ms)
  FAIL  OrderTotals (86 ms)
          Runtime error: Constraint "MyApplication.OrderTotalIsPositive" violated.
  PASS  ShippingRules (240 ms)
3 documents: 2 passed, 1 failed.
```

**A D4 test script in this product is an ordinary document that runs.** It creates what it needs, exercises it, and a failure is an error raised out of one of its batches: there are no assertions, no expected results and no result files. That is how this repository's own 136 coverage scripts are written, and it is all `test` means by a test — it runs each document and records whether it raised.

So **nothing is inferred from a document's name**: every `*.d4` document the server lists for the library is run, in order of name. That is every file at the top level of the library's `Documents\` folder whose name a server will list it under — a file like `my-script.d4` is not a document to any server, so this verb cannot run it and cannot see that it is there; `dataphor library validate` reports such a file. Point this verb at a library whose documents are tests. Pointing it at a shipped application library would run that library's own registration and upgrade scripts against the instance. `--document <name>`, repeatable, narrows the run to the documents named; a name is matched exactly, and one that matches nothing is a command-line error listing the documents the library has.

Three more things decide what a run does.

- **Which server, and which files.** The connection options apply, so `test` can run against a server that is already running. It then runs the documents **that server** holds in its own library directory, not files on the machine the command was typed on. With `--in-process` the two are the same thing, because the engine is started on the directories the command line names.
- **`--isolate`** gives each document a freshly started engine of its own, in a temporary instance directory it deletes afterwards, with the Frontend library and the library under test registered in it. It needs `--in-process`. The default shares one server and one session and gives each document a process of its own, which is cheaper and is what a quick run wants — but a document can then leave the catalog in a state that breaks the document after it, and the report would blame the wrong one. The report says which mode it ran in for exactly that reason.
- **`--timeout <seconds>`**, 120 by default, is what one document gets before the run gives up on it. A document that does not finish is stopped and is a failure saying so, and the run goes on to the next one. If it could not be stopped, the failure says that it may still be running, in which case the documents after it may have run beside it. The library under test must be available to the server (`dataphor library list` says whether it is), and the **Frontend library must be registered**, because a library's documents are read through its document system.

`test` is deliberately not this repository's own test harness. It carries no list of known failures, no expected error text and no record of what passed last time: it runs the documents and says which of them raised. Keeping a baseline of what is expected to fail is a job for whatever runs `test`.

## The encoding of what the program writes

Both of the program's output streams are **UTF-8 with no byte-order mark**, whether they go to a console, a file or a pipe. That is what makes a redirected script or report readable by anything that reads UTF-8, and it is why an exported D4 script keeps every character an application's own names, titles and descriptions use. Standard input is read as the console gives it; the only thing the program ever reads from it is the word `yes`.

A console that is still configured for a legacy raster font may show a box or a blank where a non-ASCII character should be. That is the font and not the output: redirect the same command to a file and the bytes are there.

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
    "secureTransport": false, "certificateStoreLocation": "LocalMachine", "certificateStoreName": "My",
    "certificateThumbprint": null, "certificateSubjectName": null,
    "serviceName": "Alphora Dataphor (Dataphor)", "serviceState": "running" }
]
```

A setting the instance leaves empty is `null` rather than an empty string, so that *not set* can be told from *set to nothing*; `overrideListenerPortNumber` is `0` for the standard listener port. `serviceState` carries the same words the text listing shows.

### A catalog check

`dataphor catalog verify --output json` writes one object, and no progress lines:

```json
{
  "succeeded": false,
  "objectsChecked": 4318,
  "elapsedMilliseconds": 19204.3,
  "failureCount": 1,
  "failures": [
    { "id": 3471, "name": "MyApplication.OrderSummary", "library": "MyApplication", "message": "Runtime error: …" }
  ]
}
```

`succeeded` is what the exit code says. `objectsChecked` counts every object asked for, failures included, and `elapsedMilliseconds` is the time the walk took and not the time the command took — starting an engine with `--in-process` costs seconds of its own before the walk begins. A `message` carries the error and the causes under it, separated by line breaks.

The other two catalog verbs write no JSON: `rebuild`'s result is a step-by-step report and `export`'s is a D4 script, so neither takes `--output`. Nor do `library register` and `library validate`, whose results are step-by-step and problem-by-problem reports.

### A library listing

`dataphor library list --output json` writes one array, with an object per library:

```json
[
  { "name": "MyApplication", "registered": false, "versionOnDisk": "2.3.1", "versionRegistered": null,
    "defaultDevice": null, "directory": null, "suspectReason": null }
]
```

`registered` is `null` — not `false` — for `--available`, because that listing asked no server and so cannot say. `versionRegistered` is `null` for a library that is not registered, `versionOnDisk` is `null` for one that is registered and no longer in any library directory, and `directory` is `null` where the library is in the default library directory. `suspectReason` carries why the server could not load the library, and is `null` for every library it can.

### A test run

`dataphor library test --output json` writes one object, and no per-document lines:

```json
{
  "succeeded": false, "library": "MyApplication.Tests", "mode": "shared",
  "documentCount": 3, "passed": 2, "failed": 1,
  "documents": [
    { "name": "CustomerRules", "succeeded": true, "timedOut": false, "elapsedMilliseconds": 124.3, "message": null },
    { "name": "OrderTotals", "succeeded": false, "timedOut": false, "elapsedMilliseconds": 86.1, "message": "Runtime error: …" }
  ]
}
```

`mode` is `shared` or `isolated`, which matters when reading a failure: in `shared` mode an earlier document may be what broke a later one. `documents` is in the order the documents ran. `timedOut` tells a document that ran out of time from one that raised, and `message` carries the error and the causes under it, separated by line breaks.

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

A mistyped option is a command-line error (code 2) and never anything else — it is not quietly taken as the name of a script file, or of a library. So is a combination that cannot mean what it says: both password options at once, a script given two ways, `--in-process` beside `--host`, `--port` or `--alias`, a `--logging` that is neither `on` nor `off`, a `--timeout` of zero or less, `--library` beside `--server-state` on an export, `--output` on an export at all, an export's `--library` or `--output-file` given no value, a `--yes` with no `--fresh`, a `--fresh` without `--in-process`, a rebuild with nothing to do, `--available` beside a switch that names a server to connect to or beside `--instance-directory`, `--isolate` without `--in-process`, or a `library validate` with no `--library-directory`. Three refusals are code 2 although they are decided after the command line is read, because what is wrong is still the command line: a `--fresh` against an instance whose catalog is not a file, a `--fresh` against an instance whose catalog store connection string names no file at all, and a `library test --document` naming a document the library has not got.
