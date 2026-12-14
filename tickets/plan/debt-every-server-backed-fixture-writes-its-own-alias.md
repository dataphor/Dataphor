description: Nine test fixtures each hand-build the same small object that tells the client where the server they just started is listening, differing only in a label, and each one repeats the explanation of why it has to be built that way.
architecture: docs/modernization-plan.md#ws3-test-suite
files: tests/TestFixtures/HostedInstance.cs, tests/UI.Tests/AttachedDataViewTest.cs, tests/UI.Tests/ClipboardActionTest.cs, tests/UI.Tests/DebuggerPauseWaitTest.cs, tests/UI.Tests/FormActivationRoundTripTest.cs, tests/UI.Tests/FormDesignerCopyNodeTest.cs, tests/UI.Tests/FormSaveRuntimeStateTest.cs, tests/UI.Tests/WindowsClientSmokeTest.cs, tests/DAE.Server.Tests/OutOfProcessClientTest.cs
difficulty: easy
tradeoffs: The duplicated lines only fill in four properties of a value object, a copy that drifts fails its own fixture immediately and nothing else, and the obvious home for the shared version would give the shared fixture library its first reference to the client assembly - a reference it deliberately has not got - so a maintainer may reasonably say seven small copies cost less than that coupling.
----
## What is duplicated

A fixture that starts a server in its own process through `HostedInstance` has to tell the client how to reach it, and every one of them does it the same way: a `ConnectionAlias` whose `InstanceName`, `HostName` and `OverridePortNumber` come straight off the instance it just started, and whose `Name` is a label of the fixture's own choosing. Nothing else varies.

Measured 2026-12-13: there are eight methods called `NewAlias` that do this - seven in `tests/UI.Tests` (`AttachedDataViewTest`, `ClipboardActionTest`, `DebuggerPauseWaitTest`, `FormActivationRoundTripTest`, `FormDesignerCopyNodeTest`, `FormSaveRuntimeStateTest`, `WindowsClientSmokeTest`) and one in `tests/DAE.Server.Tests/OutOfProcessClientTest`, which takes the label as a parameter - plus a ninth construction inline in `tests/UI.Tests/WindowsClientProcess.cs`. The seven in `tests/UI.Tests` are identical but for the label string.

The documentation is duplicated with it, which is the part worth noticing. The reason this has to be an alias *object* and never an alias *name* is real and not obvious - a name resolves through the machine's and the user's `Aliases.config`, and resolving those two paths creates both folders, which is the machine-state problem that made the deleted client test project unrunnable (recorded as known defect K18). Six of the seven copies carry a remark saying so: `AttachedDataViewTest` states it at length, `WindowsClientSmokeTest` states its own version, and four point at `AttachedDataViewTest.NewAlias` as the authority. The seventh (`FormDesignerCopyNodeTest`) carries only the one-line summary. A reader meeting most of them has to follow a cross-reference to learn why the code is shaped this way.

## What the change should establish

One place a fixture asks for the alias of the instance it is holding, so that a fixture writes a label and inherits the shape - and so that the reason lives once, where the code is, rather than in six remarks pointing at a seventh.

The design question the work has to answer first, and the reason this is not purely mechanical: the natural home is `HostedInstance` itself (`tests/TestFixtures`), which already owns `InstanceName`, `PortNumber` and `LoopbackAddress` - but `ConnectionAlias` lives in the client assembly (`src/client/DAE.Client`), which `Dataphor.TestFixtures` does not reference and, by the comment in its project file, holds nothing but the server-hosting pieces the two test projects share. So either that project takes a client reference, or the shared version lives in each test project instead - which leaves two copies rather than nine, and keeps `tests/UI.Tests` able to spell its own label. Pick one and write down why.

## Not in scope

The ninth site, `WindowsClientProcess`, writes a private alias *file* for a client process to read rather than handing an object to a data session; whether it can share anything here is a separate question and probably answers no.
