description: Running a Dataphor server from an administrator session on a machine where Dataphor was never installed quietly adds a permanent entry to that machine's Windows event-log registry. A program trying something out should not leave a mark on the computer.
architecture: docs/modernization-plan.md#ws5-client-server-protocol-and-hosting
files: src/engine/Server/Server/Server.cs, src/hosts/Host/DataphorHost.cs
tradeoffs: It has always done this, the installer creates the same entry for a real installation so nothing an operator deploys is affected, and the change means an elevated server run from an unpacked build loses its Windows event-log entries — which is where someone diagnosing a start-up failure might look first.
----
## What happens now

A Dataphor server writes two logs: a rolling text file in the instance's own folder, and — when the process is running with administrator rights — entries in the Windows event log, under a log source named `Dataphor Server`. If that source is not registered on the machine, the server **registers it**, in `Server.StartLog` (`src/engine/Server/Server/Server.cs`). Registering an event-log source is machine-wide and permanent: it writes to the machine's registry and survives the program, the instance and any uninstall the product performs.

For an installed product this costs nothing, because the installer registers the same source itself (`installer/msi/Service.wxs`), so the server finds it already there and only writes entries. The case that matters is the other one: somebody unpacks a build, opens an administrator prompt, runs a server to try a configuration or reproduce a problem, and the machine is marked. Nothing told them, nothing undoes it, and the mark is indistinguishable from an installation's.

## Why this is worth changing

The product already decided the same question the other way, one layer up. The host program's own logging only attaches to the Windows event log **if the source is already there**, and the comment at that site says why: "Adding the provider regardless would be worse: writing to a source that does not exist creates it, under this program's name rather than the server's, splitting a deployment's event log entries between two sources." So the host program refuses to create a source as a side effect of running, while the engine inside it still does. That is an inconsistency within one process.

It is also the reason a hosted server cannot simply be left logging in automated runs. The test suite turns logging off everywhere for exactly this, and `host-logging-variable` added an environment variable so that the shipped server programs can be told the same. Those keep the mark away by turning the whole log off; this would keep it away without giving anything up.

## What it should do instead

Write to the Windows event log when the source is registered, and write only the instance's own log file when it is not — the same rule the host program's logger already follows, and no new setting. An operator who wants the event-log entries from a server that was not installed by the installer registers the source once, which is a documented one-line operation and is what an installation does for them.

## What to think about before this is work

- **What is lost.** An elevated server started from an unpacked build currently gets its start-up and error messages in the Windows event log; afterwards it would get them only in the instance's log file, which is in a folder the person running it chose. Whether that is a real loss depends on where somebody actually looks first when a server will not start — worth asking the owner rather than assuming.
- **Whether the rule belongs in one place.** Two sites now answer "may I use the Windows event log" and would then answer it the same way for the same reason. A single helper that both ask is the obvious shape, but the engine must not take a dependency on the hosting assembly, so where it lives is a real question.
- **Documentation.** The behaviour is described in the administration pages and in the migration notes for the service; both would need a line. An entry affecting what a deployment sees in its event log is a migration note.
