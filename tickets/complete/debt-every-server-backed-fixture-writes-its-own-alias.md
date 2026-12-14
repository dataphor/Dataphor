description: Nine test fixtures each hand-built the same small object that tells the client where the server they just started is listening, and six repeated the explanation of why it has to be built that way; the construction and the explanation now live once, in the shared fixture library that owns the server.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/TestFixtures/HostedInstance.cs, tests/TestFixtures/OutOfProcessInstance.cs, tests/TestFixtures/Dataphor.TestFixtures.csproj, tests/UI.Tests/AttachedDataViewTest.cs, tests/UI.Tests/ClipboardActionTest.cs, tests/UI.Tests/DebuggerPauseWaitTest.cs, tests/UI.Tests/FormActivationRoundTripTest.cs, tests/UI.Tests/FormDesignerCopyNodeTest.cs, tests/UI.Tests/FormSaveRuntimeStateTest.cs, tests/UI.Tests/WindowsClientSmokeTest.cs, tests/UI.Tests/WindowsClientProcess.cs, tests/DAE.Server.Tests/OutOfProcessClientTest.cs, AGENTS.md
----
## What landed

`Dataphor.TestFixtures` took a project reference to `src/client/DAE.Client` and the connection-alias construction moved onto the instance classes there (`ticket(implement): debt-every-server-backed-fixture-writes-its-own-alias`).

- `HostedInstance.NewAlias(aliasName, instanceName, hostName, portNumber)` - static, beside `Configuration` and `NewHost` as those are, so an instance class other than `HostedInstance` can hand it its own three values. It carries the single remark assembled from the two long copies that were deleted, covering: an object and never a name, with the `AliasManager`/`Aliases.config` folder-creation reason and its tie to known defect K18; why the port is given outright; a fresh object per call, with the `DAEConnection.Open` history that made that matter; and where the one named-alias case in the suite gets its alias from instead.
- `HostedInstance.NewAlias(aliasName)` - the instance overload, passing `LoopbackAddress`. No `HostName` property was added to `HostedInstance`: it always listens on the loopback literal, whatever its `shouldListen` argument, which only decides whether a listener service runs on the second port.
- `OutOfProcessInstance.NewAlias(aliasName)` - delegates to the static one with its own `HostName`, which is the machine's own name for a listening child. `ShippedHostInstance` got nothing; nothing reaches it through an alias.

The nine hand-built aliases are gone: the seven private `NewAlias()` methods in `tests/UI.Tests`, the one in `tests/DAE.Server.Tests/OutOfProcessClientTest` (two call sites) and the inline construction in `WindowsClientProcess.WriteAliasList`, which now opens with `instance.NewAlias(_aliasName)` and keeps its `SessionInfo.UserID = "Admin"` line and its own remarks. The two `<see cref="NewAlias"/>` pointers in `OutOfProcessClientTest` were repointed at `OutOfProcessInstance.NewAlias`; every other pointer lived inside one of the deleted doc comments.

## Review findings

The implement-stage diff was read before the handoff summary. Everything below was checked by reading the code and running it; the three fixes are in the review commit.

**Fixed in this pass (three, all minor).**

- **A fact drifted while the six remarks were merged.** The merged remark read "the deleted client test project unrunnable (known defect K18, which named "LocalInstance", ...)", attaching the name to the K18 record. The record in `docs/modernization-plan/known-defects.md` does not name it; the deleted provider case did, which is what the `OutOfProcessClientTest` copy had said. Reworded at `tests/TestFixtures/HostedInstance.cs` so the name belongs to the deleted case again.
- **A comment that was true at seven sites became false as one.** The per-site comment on `OverridePortNumber` said "this instance serves no listener" / "the child serves no listener", which held at every site it was written at. Generalized to "these instances serve no listener" on a shared method it is simply wrong: both instance classes take a `shouldListen` argument, and `CoreWcfProtocolTest`, `HostBindingHookTest`, `HostStopSynchronizationContextTest` and the coverage runner's `ServerLink` child all pass it true. Reworded to the claim that holds for every caller - the caller already knows the port, and an instance here may well serve no listener.
- **`AGENTS.md` did not move with the project header.** The project header comment of `Dataphor.TestFixtures.csproj` gained a clause saying the library now also holds the alias; its twin sentence in `AGENTS.md` (the `tests/` row of the repository-layout table), which lists what that library holds, did not. Clause added there too.

**Checked and correct.**

- **The two host names did not collapse**, which was the one way this refactor could have broken a caller silently. The `HostedInstance` overload passes `LoopbackAddress`, the `OutOfProcessInstance` one passes its own `HostName`, and the static signature takes `hostName`, so neither caller can omit it. Read `NewHost`, which sets the host name to the loopback literal unconditionally, to confirm that a `HostedInstance` constructed with `shouldListen: true` still listens on loopback and so the hard-coded literal is right for every one of them.
- **The labels moved verbatim**, all nine, including `FormDesignerCopyCase` (not `FormDesignerCopyNodeCase`) and `UISmokeCase`.
- **The call sites are behaviour-identical.** Each formerly read `_instance.InstanceName` and `_instance.PortNumber` and now reads the backing field directly inside the instance class; both properties are plain expression-bodied field reads, so nothing changed but the spelling.
- **No `using` went stale.** All five UI fixtures that named `ConnectionAlias` through `using Alphora.Dataphor.DAE.Client` still need that directive for `DataSession`; the other two spelled the type out as `DAE.Client.ConnectionAlias` and never had one.
- **No cross-reference dangles** - checked properly, which the handoff's check could not be (see below): every new `cref` resolves, and the only unresolvable one in these three projects is pre-existing, in `tests/UI.Tests/ControlConstruction.cs:396`, a file this diff does not touch.
- **Source hygiene held.** All twelve files kept their byte-order mark and CRLF endings, and so do the three files this review edited (verified byte-wise: no line in `HostedInstance.cs` lacks a carriage return, and its mark is still there).
- **`AliasManagerTest` was right to be left alone.** It builds a `ConnectionAlias` by hand too, but for an instance that does not exist, on a fixed port, to write an alias file the test then reads back; it starts no server, so there is nothing for `NewAlias` to be given. The `AGENTS.md` wording was chosen to say "every fixture that reaches a server" rather than "the one place that builds one" for that reason.
- **Nothing else was owed.** No migration note (`Dataphor.TestFixtures` is `IsPackable=false` and is in no layout project, and no product type, format, error code or setting was touched) and no architecture page (`grep -rn "HostedInstance\|TestFixtures" docs/` finds only narrative rows in the plan, which stay accurate). The K18 row needed no change.

**Tests: none added, and one deliberately not added.** This moves an object construction into a shared library with no branching and no behaviour change; all nine callers open a real connection through the returned alias and fail at once if a field is wrong, which is the characterization the project's testing rule asks for and it already exists. A test asserting that `NewAlias` sets four properties would be the "wiring and constants" case that rule excludes. The one uncovered path is `OutOfProcessInstance.NewAlias` for a *listening* child, where `HostName` is the machine name: no caller asks for that today, it was uncovered before this ticket too, and a test for it would be a test of `HostName`, which is unchanged. Not worth a test and not worth a tripwire.

**Filed (one).** `backlog/debt-doc-comments-are-never-compiled` - the handoff reported "0 errors, no CS1574 (grepped)" as evidence that the new cross-references resolve. The references do resolve, but the evidence was worth nothing: **no project in this tree generates a documentation file**, so the compiler discards every documentation comment and can never report an unresolvable cross-reference. Building the solution with the check on reports 114 such warnings in 19 files (42 `CS1574`, 70 `CS1570`, 2 `CS1587`; measured 2026-12-14). Filed at the class level - turn the check on tree-wide and make those three warnings errors - rather than as a point fix, because the repair alone buys a few months. It is filed and not fixed here because 114 comment repairs across the engine are not this ticket's diff.

**Nothing parked.** No tripwires: nothing conditional turned up - the two documentation defects above are wrong now, not wrong later, so they were fixed rather than noted. No accepted-tradeoff `NOTE:` was met at any site read. The tradeoff the plan ticket accepted stands and was re-weighed once: `Dataphor.TestFixtures` now knows how a client addresses a server as well as how to start one, and both consuming test projects already referenced `DAE.Client` directly (verified in both `.csproj` files), so no assembly landed in any output folder that was not there before.

## Tests run

Build, then one widened set, run once after the three fixes.

```
dotnet build Dataphor.slnx                                     # 0 errors
dotnet test tests/UI.Tests --no-build --filter "<the seven server-backed fixtures>"
                                                               # 91 passed, 0 failed, 1 m 1 s
dotnet test tests/DAE.Server.Tests --no-build --filter "<OutOfProcessClientTest, OutOfProcessProtocolTest,
    CoreWcfProtocolTest, ServerLinkConnectionTest, AbandonedClientProcessTest, HostBindingHookTest,
    HostStopSynchronizationContextTest, NativeSessionKeepAliveTest, CliD4CommandTest,
    ShippedHostExecutableTest, AliasManagerTest>"               # 64 passed, 0 failed, 3 m 58 s
```

One ring wider than the implement stage's set: the seven UI fixtures it ran are every `tests/UI.Tests` fixture that touches a server, and the engine set adds every other fixture that constructs a `HostedInstance` or an `OutOfProcessInstance` - including the three that construct a *listening* one, which is the path the shared method's host-name argument decides - plus `AliasManagerTest`, the one other place in the suite that builds an alias. No coverage script was run and no part command: the diff touches no engine area, no build or test infrastructure and nothing every script goes through. About five minutes in total; no pre-existing failure surfaced.
