# The server group of the dataphor tool

What `dataphor server` does and the one member it added to the product to do it. Part of the [Dataphor architecture](../../../architecture.md); the groups' shared parts - the five programs, the output formats and the exit-code contract - are on [command-line-tools.md](../../command-line-tools.md), how any of these commands reaches a server is in [connecting.md](../connecting.md), and the other groups are listed on [command-groups.md](../command-groups.md).

## The server group

`dataphor server` adds no mechanism. `run` hosts an instance through the same `DataphorHost.BuildHost` the two shipped host executables run — one program's worth of hosting reached three ways, under [Hosting, protocol, discovery](../../hosting-protocol-discovery.md) — and the other five verbs reach `ServiceUtility`, `ServiceController` and `InstanceManager`, as the tray tool does.

One member was added. `list` must tell *no service registered* from *a service mid-transition*, and `GetServiceStatus` answers *unavailable* for both and for a manager it could not read at all; so `TryGetServiceStatus` sits beside it rather than replacing it, the tray tool being a shipped caller. Listing creates nothing: it resolves the instance folder without creating it and reaches no server.

`ServerCommands` is `[SupportedOSPlatform("windows")]`, as the service classes are, and the tree registers it behind an `OperatingSystem.IsWindows()` guard — which keeps that annotation off the entry point and the parse-only fixtures.
