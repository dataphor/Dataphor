# How a dataphor command reaches a server

The two shapes a `dataphor` command gets a session in, and where the configuration of the one it starts itself comes from. Part of the [Dataphor architecture](../../architecture.md); what each command group does is in [command-groups.md](command-groups.md), and the programs and their exit codes are on the parent page, [command-line-tools.md](../command-line-tools.md).

## The two connection shapes

Every command that reaches a server gets a session one of two ways, behind one small seam (`ConnectedSession`, which carries the session and whatever has to be taken down with it). A command never holds that session itself: it hands its work to `ConnectionOptions.OnASession`, which opens the session, runs the work, and then closes the session and stops an engine started in this process by the rule on [when-cleanup-fails-too.md](../how-an-error-is-reported/when-cleanup-fails-too.md). So a command that fails reports its own error, with a failure of the teardown printed beneath it. Ctrl+C runs the same teardown from a handler.

**A server somewhere else.** A `DataSession` over a `ConnectionAlias` built from `--host`, `--instance` and `--port`, or over the name of a saved alias given with `--alias`. This is the shipped client stack reaching a real server over a socket, exactly as the Windows client does. With a port given, the client builds the service address from it; without one it asks the machine's listener where the named instance is.

**An engine inside this process.** With `--in-process`, the program constructs the engine itself (`Alphora.Dataphor.DAE.Server.Server`), applies a configuration to it, starts it and connects directly. No port is opened and nothing is advertised, because the configuration a `ServerConfiguration` applies to an engine carries no network settings at all: the name, the library directories, the instance directory, the catalog store and the device settings, and nothing else.

Where that configuration comes from matters for an operator. The machine's instance list is read to find `--instance`; where the name is in it, that entry is used, and where it is not, the default configuration for that name is, with `--library-directory` and `--instance-directory` applied over it. Nothing is written back to the list, which is what makes `--in-process` safe to point at a directory that no instance has been registered for. `DATAPHOR_INSTANCE_DIRECTORY` redirects which list is read, as it does for every other Dataphor program.

That configuration is built in `ConnectionOptions` rather than taken from an `InProcessAlias` through `ServerConnection`, although that route exists and the Windows client and Dataphoria both use it. Its embedded branch calls `InstanceManager.GetInstance`, which raises *instance not found* for a name that is not in the machine's list, so it cannot serve a request to start an engine over directories an operator has just named on the command line. Building the configuration in one place covers both cases.

Because `--in-process` starts a server, the program has the same constraint the other programs that host one have: it must be able to load any catalog store a configuration can name. On .NET 10 an assembly the executable's dependency file does not name cannot be loaded by simple name, and the engine resolves its store from a class name, so the project references all three store projects. `HostProgramTest` keeps that list and the runtime layout in step.

