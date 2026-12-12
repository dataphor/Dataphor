# Troubleshooting a Dataphor Server

## Summary

This chapter is arranged by symptom rather than by subject: what you see, what it means, and what to do. It is for the person who has been called because something has stopped working and does not yet know which part of the product to read about.

It covers the **server**. The Service Configuration Utility has a per-problem table of its own at the end of [Dataphor Service](dataphor-service.md#troubleshooting), and the ClickOnce-deployed Windows client has one at the end of [Deploying the Windows Client](deploying-the-windows-client.md#troubleshooting).

## Where to look first

Two places, and nearly every answer starts in one of them.

**The instance's own log.** Each instance writes to the `Log` folder of its instance directory: `Dataphor.log` is the current one and each start rotates the previous ones to `Dataphor1.log` through `Dataphor9.log`. The instance directory is normally `%ProgramData%\Alphora\Dataphor\4\Instances\<instance name>`, but it is a setting and can be anywhere; `dataphor server list` reports it.

**The Windows event log named `Dataphor`, source `Dataphor Server`.** The server's lifecycle messages and the failures that stop it starting go here as well as to its own log — which matters when the server never got far enough to open a log file of its own.

A server told not to log writes neither, and creates neither the `Log` folder nor the event-log source. Two things tell it that: `dataphor server run --logging off`, and the environment variable `DATAPHOR_SERVER_LOGGING` set to `off` in the process that starts `DAEServer.exe` or `DAEService.exe`, which a machine or a parent process can be carrying without the instance's owner knowing (see [Dataphor Service](dataphor-service.md#installing-multiple-instances)). Either is a deliberate option, not a fault, but it is worth ruling out before concluding that a server is logging nothing — and an instance the variable silenced says so, in a line it logs as it starts, where one told by the switch says nothing, the caller having typed it. The host's own lifecycle lines are a separate matter and the variable does not reach them: an instance running as a Windows service still writes its starting and stopping lines to the `Dataphor` event log where that source already exists, so the event log can show a server starting while the instance's own log is absent.

## A statement that changes the catalog fails with error 130103

**What you see.** A statement that creates, alters or drops something fails with error **130103**: *The catalog store is locked by another session's open transaction and did not become available within n seconds.*

**What it means.** Only one session at a time may have a transaction open that has changed the catalog. A session that waits longer than the store's `BusyTimeout` for that write lock fails with this error instead of waiting forever. `BusyTimeout` is given in the instance's `catalogstoreconnectionstring`, in milliseconds, and defaults to 30000 — thirty seconds:

```xml
catalogstoreconnectionstring="Data Source=%CatalogPath%\DAECatalog.sqlite;BusyTimeout=60000"
```

**What to do.** Retry first: the error means a wait expired, not that anything is broken, and a retry commonly succeeds. If it recurs, find the session holding a long transaction that has changed the catalog, and end it.

**And the case that looks identical and is not.** The wait is a sleep-and-retry rather than a fair queue, so a session can be passed over repeatedly by sessions that arrived after it. That means **sustained concurrent schema changes alone can starve a session past the timeout with no long transaction anywhere**: with fifteen competing sessions, one 3.8-second wait was measured to span a hundred other acquisitions of the same lock, where a fair queue would have let at most fifteen through. If you look for a long transaction and there is none, this is what you are seeing, and the answer is to raise `BusyTimeout` — the setting is read when the instance starts, so the instance has to be restarted for a change to it to take effect.

## Every session's catalog changes are blocked, and no session looks busy

**What you see.** Every session's schema changes wait and then fail with 130103, repeatedly, and nothing a user is doing accounts for it.

**What it means.** A session whose **client process disappeared** while its transaction held the catalog write lock keeps that lock until the server reclaims the connection — and reclaiming it is what rolls the transaction back and releases the lock. What holds a connection open is the client's keep-alive ping and nothing else; in particular it is *not* the network channel, which a client rebuilds silently after a fault, so a channel that has gone is not what the server notices. A client that has stopped pinging is let go between **300 and 375 seconds** after its last ping, and its transaction is rolled back then. The shipped client pings every 120 seconds.

**What to do. Wait about six minutes before concluding the server is wedged.** There is no instance setting for the threshold, deliberately: its floor is the keep-alive interval compiled into the shipped client, so a lower value would start killing live sessions. (A program that hosts a server in its own process can set one in its own start-up code; nothing an instance's configuration carries reaches it.) If the block clears on its own inside that window, this was it, and the thing to investigate is why a client process vanished — a crashed client, a killed process, a lost laptop.

## The service will not start, or starts and answers nothing

Work through these, reading the instance's log and the `Dataphor` event log as you go.

- **The instance's port is already in use.** An instance whose own TCP port is held by another process does not start. Two instances given the same `portnumber`, or a port taken by something unrelated, both produce this. `dataphor server list` shows every instance's port.
- **The *listener* port being in use is not this.** A server whose listener port (8060 by default) is already taken still starts and still serves its own endpoint; it writes one warning saying that discovery is not available from it. That is the normal arrangement when more than one server runs on a machine — the first one's listener answers for all of them — so the warning is harmless.
- **The library directory cannot be written to.** A running server **writes into its library directory**: it creates folders there and can rewrite library descriptors. A directory the account the server runs as cannot write to therefore breaks a start that would otherwise work. The installer's service runs as **LocalSystem**, which has full rights to the local machine but reaches a network share as the *computer* account rather than as a user, so a library directory on a file share is the case to suspect. Note also that a directory that does not exist is *created* rather than reported, so a mistyped path produces a new empty folder and a server with no libraries rather than an error.
- **The catalog store cannot be opened.** A store class the server cannot load stops the start with error **115107**, naming the class. An instance whose settings still name the release 3.1 SQL Server Compact store, or a `.sdf` connection string, stops with error **115108**: that store is gone. The remedy for the second is to clear `catalogstoreclassname` and `catalogstoreconnectionstring`, so the instance uses the SQLite store, and rebuild the catalog from the application's own scripts.
- **The firewall covers the service executable and nothing else.** A server that starts, logs normally and cannot be reached from another machine is usually a firewall question rather than a server one. See [Ports and firewall](administration.md#ports-and-firewall), which lists the ways of hosting a server that the installer's rule does not cover.
- **The service's start parameters are no longer read.** The Windows Services control panel and the Service Configuration Utility can pass parameters when they start a service, and release 3.1 read them as a fallback instance name. This release does not: the instance is fixed from the registered command line alone. Every registration a Dataphor program writes carries `-name "<instance>"`, so this only affects a hand-made registration that carried no instance name and relied on a start parameter — which now hosts the default instance `Dataphor` instead of the one intended. Put the name in the registration itself.

## A client cannot find an instance by name

**What you see.** A client browsing the machine's instances does not list the one wanted, or lists it and cannot connect to it, or connects to something unexpected.

**What it means.** The listener answers out of the machine's instance list — the file `ServerConfigurations.config` — and **not** out of the set of running servers. So an instance is listed whether or not a server for it is running, and the port a client is given is the one recorded in the entry rather than one anybody is listening on.

**What to do.** Run `dataphor server list` and compare what it reports with what the client was told. Three specific things to look for:

- **A mistyped instance name is not refused — it is created.** `dataphor server run`, and the server a `dataphor server start` starts, both *add* the named instance to the machine's list with a default configuration and save the file. That is what makes a first start produce a working instance with no configuration at all, and it is what every release of Dataphor has done; it also means a typo leaves behind an unwanted entry on port 8061 whose library directory points at the installation's own `Libraries` folder. Check the listing after any first start.
- **An entry with no port.** `portnumber` has no default of its own, so an entry written by hand without it reads as port 0, which no client can be directed to.
- **A redirected server holding the listener.** A process started with `DATAPHOR_INSTANCE_DIRECTORY` set reads an instance list of its own — and if such a server takes the machine's listener port, it advertises *its* private instances to every client on the machine. Give such a server `shouldlisten` of `False`, or start it only while the machine's own listener is already running.

If no process on the machine hosts a listener at all, clients cannot look instances up by name; they have to be configured with the host, instance name and port directly.

## Clients behave strangely after a catalog rebuild

**What you see.** A client that was open across a catalog rebuild shows wrong or missing objects, or fails in ways that do not correspond to anything in the catalog.

**What it means.** A rebuilt catalog numbers its objects from the beginning again, so a client that was connected across the rebuild is holding a cached catalog whose object identifiers now refer to different objects.

**What to do. Restart everything that was connected** — the Windows client, the development environment, and any application or service that held a connection. This is expected rather than a fault, and it is one of the two things to do around a rebuild; the other is in [Rebuilding, exporting and checking a catalog](command-line-tools.md#dataphor-catalog-rebuild).

## The Service Configuration Utility shows one error box and then nothing

**What you see.** Started from a session that is not elevated, the Service Configuration Utility shows a single message box reading *Requested registry access is not allowed.* with no title. Dismissing it leaves no notification-area icon and no window — and the process is still running, with nothing visible, and has to be ended from Task Manager.

**What it means.** The program reconciles its *Run Configuration Utility at Startup* setting with a machine-wide registry value as it starts, and opening that value for writing needs an elevated session. Without one the whole of start-up fails, which is why no icon and no window appear.

**What to do.** Start it elevated — *Run as administrator*. Everything it does to a service (registering, unregistering, starting, stopping, setting automatic start) needs elevation in any case. End the invisible process from Task Manager if one has been left behind.

This is the program's behaviour as this release ships, and it behaved the same way on .NET Framework. If you need to see an instance's settings or its service state without elevation, `dataphor server list` does that and needs none.
