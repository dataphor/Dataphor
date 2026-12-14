description: Nine test fixtures each hand-built the same small object that tells the client where the server they just started is listening, and six repeated the explanation of why it has to be built that way; the construction and the explanation now live once, in the shared fixture that owns the server.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/TestFixtures/HostedInstance.cs, tests/TestFixtures/OutOfProcessInstance.cs, tests/TestFixtures/Dataphor.TestFixtures.csproj, tests/UI.Tests/AttachedDataViewTest.cs, tests/UI.Tests/ClipboardActionTest.cs, tests/UI.Tests/DebuggerPauseWaitTest.cs, tests/UI.Tests/FormActivationRoundTripTest.cs, tests/UI.Tests/FormDesignerCopyNodeTest.cs, tests/UI.Tests/FormSaveRuntimeStateTest.cs, tests/UI.Tests/WindowsClientSmokeTest.cs, tests/UI.Tests/WindowsClientProcess.cs, tests/DAE.Server.Tests/OutOfProcessClientTest.cs
difficulty: easy
----
## What landed

`Dataphor.TestFixtures` now takes a project reference to `src/client/DAE.Client`, and the connection-alias construction lives on the instance classes there, exactly as the plan ticket specified.

- `HostedInstance.NewAlias(aliasName, instanceName, hostName, portNumber)` - static, beside `Configuration` and `NewHost` as those are, so an instance class other than `HostedInstance` can hand it its own three values. It carries the single remark, assembled from the two long copies (`AttachedDataViewTest.NewAlias` and `OutOfProcessClientTest.NewAlias`): an object and never a name, with the `AliasManager`/`Aliases.config` folder-creation reason and its tie to known defect K18; why the port is given outright, at the `OverridePortNumber` assignment; a fresh object per call, with the `DAEConnection.Open` history that made that matter; and where the one named-alias case in the suite (`WindowsClientProcess.WriteAliasList`) gets its alias from instead.
- `HostedInstance.NewAlias(aliasName)` - the instance overload, passing `LoopbackAddress`. No `HostName` property was added to `HostedInstance`, per the ticket.
- `OutOfProcessInstance.NewAlias(aliasName)` - delegates to the static one with its own `HostName` property, with a short remark saying why that property rather than the loopback literal (a listening child listens on the machine's own name). `ShippedHostInstance` got nothing, per the ticket.

Call sites: the seven private `NewAlias()` methods in `tests/UI.Tests` and the one in `tests/DAE.Server.Tests/OutOfProcessClientTest` are gone, each replaced by `_instance.NewAlias("<label>")` at its single call site with the label verbatim - `AttachedDataViewCase`, `ClipboardActionCase`, `DebuggerPauseWaitCase`, `FormActivationRoundTripCase`, `FormDesignerCopyCase`, `FormSaveRuntimeStateCase`, `UISmokeCase`, and `DataViewCases` / `ProviderCase` in `OutOfProcessClientTest`. `WindowsClientProcess.WriteAliasList` now opens with `ConnectionAlias alias = instance.NewAlias(_aliasName);` and keeps its `SessionInfo.UserID = "Admin"` line, its own remarks about the plain file write and the `Admin` user, the serializer choice and the file write itself.

Cross-references: `OutOfProcessClientTest`'s two `<see cref="NewAlias"/>` pointers (class remark, provider-case remark) now read `<see cref="OutOfProcessInstance.NewAlias"/>`. Every other pointer at `AttachedDataViewTest.NewAlias` lived inside one of the seven deleted doc comments, so none dangles - `grep -rn NewAlias tests/` shows only the three definitions and the call sites.

The project header comment of `Dataphor.TestFixtures.csproj` now says it also holds the connection alias a test addresses the server it started with, and the new `ProjectReference` carries a per-reference comment in the style of the ones around it.

## Tests

**No new test, by the plan ticket's reasoning** - this moves one object construction into a shared library, adds no branching logic, and the eight fixtures that call it each open a real connection through the returned alias and fail immediately if a property is wrong. No existing test's expected value changed.

Run (targeted set, as the implement-stage rule asks):

```
dotnet build Dataphor.slnx                                    # 0 errors, no CS1574 (grepped)
dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~AttachedDataViewTest|FullyQualifiedName~ClipboardActionTest|FullyQualifiedName~DebuggerPauseWaitTest|FullyQualifiedName~FormActivationRoundTripTest|FullyQualifiedName~FormDesignerCopyNodeTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~WindowsClientSmokeTest"
                                                              # 91 passed, 0 failed, exit 0
dotnet test tests/DAE.Server.Tests --no-build --filter "FullyQualifiedName~OutOfProcessClientTest"
                                                              # 6 passed, 0 failed, exit 0 (exit code read, not the summary line)
```

That is every fixture the diff touches. No pre-existing failure surfaced.

## What a reviewer should check

- **The two host names did not collapse.** `HostedInstance.NewAlias(string)` passes `LoopbackAddress`; `OutOfProcessInstance.NewAlias(string)` passes its own `HostName`, which is `Environment.MachineName` for a listening child. The static signature takes `hostName`, so neither caller can omit it. `OutOfProcessClientTest` passing exercises the non-listening child; the listening path is the ServerLink coverage script, which does not build an alias through this method, so the machine-name branch of `HostName` is not newly covered by anything here - it was not before either.
- **The labels moved verbatim.** Worth a read of the diff against the list above, `FormDesignerCopyCase` in particular (not `FormDesignerCopyNodeCase`).
- **The one remark says everything the six said.** It was assembled rather than rewritten, but the assembly is a judgment call: check that nothing a reader needed was dropped, and that the "an object, never a name" sentence still reads sensibly next to `WriteAliasList`, which exists to give the client a name. `WriteAliasList`'s own remark explains that locally and was kept.
- **No source hygiene drift.** All twelve files kept their byte-order mark and CRLF endings throughout (verified: no line in any of them lacks a carriage return); nothing else was reformatted.

## Known gaps / nothing parked

No tripwires and no accepted tradeoffs were recorded in this ticket - nothing conditional turned up. No migration note and no architecture text: `Dataphor.TestFixtures` is a test library that ships nowhere (`IsPackable=false`, not in `tools/layout/Layout.csproj`), and no product type, member, file format, error code or configuration was touched. `grep -rn NewAlias docs/ AGENTS.md` is still empty, and the K18 row in `docs/modernization-plan/known-defects.md` stays accurate as written.

The tradeoff the plan ticket accepted stands and is worth the reviewer's eye once: `Dataphor.TestFixtures` is no longer purely about hosting a server - it now also knows how a client addresses one. Both consuming test projects already referenced `DAE.Client` directly, so the new project reference puts no assembly in any output folder that was not there before.
