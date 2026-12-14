description: Nine test fixtures each hand-build the same small object that tells the client where the server they just started is listening, and six of them repeat the explanation of why it has to be built that way; move the construction and the explanation into the shared fixture that owns the server.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/TestFixtures/HostedInstance.cs, tests/TestFixtures/OutOfProcessInstance.cs, tests/TestFixtures/Dataphor.TestFixtures.csproj, tests/UI.Tests/AttachedDataViewTest.cs, tests/UI.Tests/ClipboardActionTest.cs, tests/UI.Tests/DebuggerPauseWaitTest.cs, tests/UI.Tests/FormActivationRoundTripTest.cs, tests/UI.Tests/FormDesignerCopyNodeTest.cs, tests/UI.Tests/FormSaveRuntimeStateTest.cs, tests/UI.Tests/WindowsClientSmokeTest.cs, tests/UI.Tests/WindowsClientProcess.cs, tests/DAE.Server.Tests/OutOfProcessClientTest.cs
difficulty: easy
----
## What is duplicated

A fixture that starts a server of its own has to tell the client how to reach it, and every one does it the same way: a `ConnectionAlias` whose `InstanceName`, `HostName` and `OverridePortNumber` come straight off the instance it just started, and whose `Name` is a label of the fixture's own choosing. Nothing else varies.

Measured 2026-12-13, re-checked 2026-12-14: eight private methods called `NewAlias` - seven in `tests/UI.Tests` (`AttachedDataViewTest`, `ClipboardActionTest`, `DebuggerPauseWaitTest`, `FormActivationRoundTripTest`, `FormDesignerCopyNodeTest`, `FormSaveRuntimeStateTest`, `WindowsClientSmokeTest`), identical but for the label string, and one in `tests/DAE.Server.Tests/OutOfProcessClientTest`, which takes the label as a parameter and reads `HostName` off its instance rather than naming the loopback constant - plus a ninth construction inline in `tests/UI.Tests/WindowsClientProcess.WriteAliasList`, which is the same four properties plus `SessionInfo.UserID`.

The documentation is duplicated with it, which is the part worth noticing. The reason this has to be an alias *object* and never an alias *name* is real and not obvious: a name resolves through the machine's and the user's `Aliases.config`, and merely resolving those two paths creates both folders, which is the machine-state problem that made the deleted client test project unrunnable (known defect K18, `docs/modernization-plan/known-defects.md`). Six of the seven `tests/UI.Tests` copies carry a remark saying so - two state it at length and four point at `AttachedDataViewTest.NewAlias` as the authority - and the seventh (`FormDesignerCopyNodeTest`) carries only a one-line summary. A reader meeting most of them has to follow a cross-reference to learn why the code is shaped this way.

## The design decision, and why

**`Dataphor.TestFixtures` takes a project reference to `src/client/DAE.Client`, and the alias construction lives on the instance classes there.** A fixture then writes `_instance.NewAlias("AttachedDataViewCase")` and inherits the shape, and the reason lives once, at the code, rather than in six remarks pointing at a seventh.

The alternative - one shared copy per test project, leaving two rather than nine - was rejected. It keeps the duplicated reason (twice instead of six times, in two projects that cannot see each other's), and it buys nothing: the coupling it avoids is not real. `Alphora.Dataphor.DAE.Client` is a plain `net10.0` library since `ui-client-layering`, it already references `src/engine/Server`, which `Dataphor.TestFixtures` references too, and **both test projects that reference `Dataphor.TestFixtures` already reference `DAE.Client`** (`tests/UI.Tests/UI.Tests.csproj` for `DataSession`/`DataView`, `tests/DAE.Server.Tests/DAE.Server.Tests.csproj` for the same plus the ADO.NET provider), so the reference puts no assembly in any output folder that is not already there, and there are no other consumers of `Dataphor.TestFixtures` (checked: `grep -rl Dataphor.TestFixtures.csproj --include=*.csproj` returns exactly those two). Every target framework involved is `net10.0`, so nothing about the Windows-only test project changes. The project's own header comment, which currently says it holds nothing but the server-hosting pieces, is the thing that has to be updated rather than the thing that decides this.

The tradeoff being accepted: `Dataphor.TestFixtures` is no longer purely about hosting a server - it also knows how a client addresses one. That is the right seam for this suite, because the thing being shared is precisely *how a test reaches the server it started*, which is what the project exists for.

### The shape

In `tests/TestFixtures/HostedInstance.cs` (add `using Alphora.Dataphor.DAE.Client;`), following the static-beside-instance pattern the class already uses for `Configuration` and `NewHost`:

```csharp
// The one body and the one remark. Static, like Configuration and NewHost, so that an instance class
// that is not this one can hand it its own three values.
public static ConnectionAlias NewAlias(string aliasName, string instanceName, string hostName, int portNumber)

// This instance's alias, under the given label.
public ConnectionAlias NewAlias(string aliasName)
```

In `tests/TestFixtures/OutOfProcessInstance.cs`, one instance method delegating to the static one - which is already this file's idiom, it calling `HostedInstance.Configuration` and `HostedInstance.LoopbackAddress` today:

```csharp
public ConnectionAlias NewAlias(string aliasName)   // => HostedInstance.NewAlias(aliasName, _instanceName, HostName, _portNumber)
```

Note that `OutOfProcessInstance` passes its own `HostName` property (machine name when it serves a listener, loopback otherwise) and `HostedInstance` passes `LoopbackAddress`; that difference is why the static method takes the host name rather than assuming loopback, and it must be preserved. `HostedInstance` gains **no** `HostName` property - nothing but `NewAlias` would read it.

`ShippedHostInstance` exposes the same three values but no fixture builds an alias from it today; do not add a `NewAlias` to it. If one is ever needed the static method is right there.

### What the one remark has to say

Assemble it from the two long copies - `AttachedDataViewTest.NewAlias` and `OutOfProcessClientTest.NewAlias` - rather than writing it fresh; between them they already say everything, and the sentences are the record. It must carry:

- An object, never a name: `AliasManager` resolves a name against `%ProgramData%\Alphora\Dataphor\<major>\Aliases.config` and the user's own copy, and merely resolving those paths creates both folders (`PathUtility.CommonAppDataPath` and `UserAppDataPath` create what they return). That is the machine state that made the deleted client test project unrunnable (known defect K18), and nothing here may reintroduce it. `src/windows/WindowsClient/Start.cs` hands `DataSession.Alias` an alias object the same way.
- Why the port is given outright: so that the client builds the service URI from it rather than asking a listener where the instance is; these instances serve no listener. (Keep this where the `OverridePortNumber` assignment is, as both long copies do.)
- A fresh object per call rather than one shared, so that nothing one client does to its alias can reach another - which was not hypothetical: `DAEConnection.Open` used to stamp its environment name onto the alias it was handed, where it outlived the connection. That is a property of this method now, so it belongs in this remark.
- That the one place in the suite which *does* start from a named alias - the shipped client `WindowsClientSmokeTest` launches - writes a private alias file instead and points the client at it through `AliasManager`'s alias-directory override (`WindowsClientProcess.WriteAliasList`).

## Edge cases & interactions

- **The two host names must not collapse into one.** `HostedInstance` always listens on `LoopbackAddress`; `OutOfProcessInstance.HostName` returns `Environment.MachineName` when that child serves a listener. A shared method that hard-codes loopback would silently break the listener-serving cases. *Verified by:* the signature itself - the static method takes `hostName`, so neither caller can omit it - plus `OutOfProcessClientTest` passing.
- **The labels are not interchangeable and must move verbatim to the call sites.** Each fixture's current string, unchanged: `AttachedDataViewCase`, `ClipboardActionCase`, `DebuggerPauseWaitCase`, `FormActivationRoundTripCase`, `FormDesignerCopyCase` (note: *not* `FormDesignerCopyNodeCase`), `FormSaveRuntimeStateCase`, `UISmokeCase`; `OutOfProcessClientTest` keeps passing `DataViewCases` and `ProviderCase` from its own call sites. *Verified by:* inspection of the diff against the list above.
- **Cross-references go stale in both directions.** Removing the seven private methods dangles every `<see cref="AttachedDataViewTest"/>'s NewAlias` and `AttachedDataViewTest.NewAlias` remark (`ClipboardActionTest`, `DebuggerPauseWaitTest`, `FormActivationRoundTripTest`, `FormSaveRuntimeStateTest`), and `OutOfProcessClientTest`'s two `<see cref="NewAlias"/>` references (its class remark and the provider case's remark) point at a method that is no longer in that class. Retarget them at `HostedInstance.NewAlias` / `OutOfProcessInstance.NewAlias`, or delete the pointer where the remark it pointed at is gone and the sentence no longer earns its place. *Verified by:* `grep -rn NewAlias tests/` finding no reference to a method that no longer exists, and a build with no `CS1574` (a cref that does not resolve).
- **The `using` directives do not change.** Every one of the five `tests/UI.Tests` fixtures that imports `Alphora.Dataphor.DAE.Client` also uses `DataSession` from it, so no import becomes unused; `FormActivationRoundTripTest` and `FormSaveRuntimeStateTest` never imported it at all - they spell `DAE.Client.ConnectionAlias` in full, and after this change name no type from that namespace, which is a small improvement rather than a problem. *Verified by:* inspection (checked 2026-12-14).
- **`WindowsClientProcess.WriteAliasList` keeps its file write and loses only the construction.** The ticket that filed this put the site out of scope on the grounds that it writes an alias *file* for a client process to read. The file write, the serializer choice and the alias-*name* question all stay exactly as they are - but the object it builds is the shared one plus `alias.SessionInfo.UserID`, so it calls `instance.NewAlias(_aliasName)` and then sets `SessionInfo.UserID`, dropping its copy of the four assignments and the `OverridePortNumber` comment. Keep its remarks about why this is a plain file write rather than `AliasManager.SaveConfiguration`, and about the `Admin` user. This is the one place the shared method's "an object, never a name" remark reads oddly, since the file exists to give the client a name; the local remark already explains that and must stay. *Verified by:* `WindowsClientSmokeTest` passing - it is the only caller, and the client cannot start if the file is wrong.
- **Nothing product-facing changes.** `Dataphor.TestFixtures` is a test library that ships nowhere (`IsPackable=false`, not in `tools/layout/Layout.csproj`), and no type, member, file format, error code or configuration an application could see is touched - so **no migration note and no architecture-document text**. `docs/` mentions `HostedInstance` but no `NewAlias`; the K18 row in `docs/modernization-plan/known-defects.md` already describes the connection-alias-object rule and stays accurate. *Verified by:* `grep -rn NewAlias docs/ AGENTS.md` finding nothing (checked 2026-12-14).

## Tests

**No new test.** This changes no product behaviour and adds no branching logic: it moves one object construction into the fixture library the fixtures already share. The eight fixtures that call it are its test - every one of them opens a real connection through the alias and fails immediately if a property is wrong - and a test that asserted the four properties of the returned object would be a test of the assignment statements themselves. No existing test's expected value changes.

## TODO

- Add the `ProjectReference` to `..\..\src\client\DAE.Client\DAE.Client.csproj` in `tests/TestFixtures/Dataphor.TestFixtures.csproj`, with a comment saying what it is for (`ConnectionAlias`, the alias object a fixture hands a client) - matching the per-reference comment style the rest of that `ItemGroup` already has. Update the project's header comment, which says the project holds the server-hosting pieces, to say that it also holds how a test addresses the server it started.
- Add the static `NewAlias(aliasName, instanceName, hostName, portNumber)` and the instance `NewAlias(aliasName)` to `HostedInstance`, with the single remark assembled from the two long copies as listed above. Add `using Alphora.Dataphor.DAE.Client;` to that file.
- Add the instance `NewAlias(aliasName)` to `OutOfProcessInstance`, delegating with its own `HostName`.
- Replace each of the seven private `NewAlias` methods in `tests/UI.Tests` with a call at the one site each has, carrying the fixture's label verbatim. Delete the duplicated remarks; retarget the surviving cross-references.
- Replace `OutOfProcessClientTest.NewAlias`, moving the two `<see cref="NewAlias"/>` pointers in that file to `OutOfProcessInstance.NewAlias`.
- Replace the construction in `WindowsClientProcess.WriteAliasList` with `instance.NewAlias(_aliasName)` plus the `SessionInfo.UserID` line, keeping that method's own remarks.
- Preserve each file's indentation (tabs), CRLF line endings and byte-order-mark state; reformat nothing else.
- Build and run the targeted tests:

```
dotnet build Dataphor.slnx
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~AttachedDataViewTest|FullyQualifiedName~ClipboardActionTest|FullyQualifiedName~DebuggerPauseWaitTest|FullyQualifiedName~FormActivationRoundTripTest|FullyQualifiedName~FormDesignerCopyNodeTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~WindowsClientSmokeTest"
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~OutOfProcessClientTest"
```

  These are every fixture the diff touches. Name the filters in the handoff. Read the exit code of the `DAE.Server.Tests` run, not its summary line (`StatementChangeCheckSetUp` fails a run in fixture teardown while the summary still prints `Passed!`).
- Check the build printed no `CS1574`, and that `grep -rn "NewAlias" tests/` shows no pointer at a method that no longer exists.
