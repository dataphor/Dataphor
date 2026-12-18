# Dataphor architecture

How the system fits together as of the last 3.1-era commit (2019), written as the orientation map for the modernization. Where the modernization changes something, the change is described in [modernization-plan.md](modernization-plan.md); this document describes what exists. Paths are those of the reorganized repository; the plan's [old → new table](modernization-plan.md#repository-layout) maps the paths used before it.

## The idea in one paragraph

An application is written as a **D4 library**: scripts that declare types, tables, views, constraints, references and operators, plus optional form documents. The **Dataphor server** compiles D4, stores the resulting catalog, and executes queries by pushing as much as it can down to SQL back ends through **devices** and doing the rest itself. The **Frontend** library looks at the catalog — keys, references, metadata tags — and *derives* user-interface forms (browse, edit, add, lookups, master/detail) as XML documents. A **client** downloads a form document, builds a tree of UI nodes from it and binds the nodes to live server cursors. A customer's system is therefore mostly D4 and tags, with hand-customized forms and occasional C# extensions.

## Layers and assemblies

```
 ┌──────────────────────────── clients ─────────────────────────────┐
 │ Dataphoria IDE          Windows client                           │
 │ src/windows/Dataphoria  src/windows/WindowsClient (exe),         │
 │                         src/windows/Frontend.Client.Windows      │
 │        └── Frontend.Client  — node tree, form loader, Pipe       │
 │        └── DAE.Client.Controls — WinForms data-aware controls    │
 │        └── DAE.Client — DataSession, DataView, DataSource        │
 │        └── Client — WCF proxy + LocalServer (client catalog cache)│
 └───────────────────────────────┬──────────────────────────────────┘
        WCF, net.tcp, binary encoding: IDataphorService (88 operations)
 ┌───────────────────────────────┴──────────────────────────────────┐
 │ hosts: one program, two names - DAEServer.exe, DAEService.exe    │
 │ Server.Hosting — DataphorServiceHost, ListenerServiceHost        │
 │ Server — RemoteServer*, persistent catalog, WCF services,        │
 │          library loading, NativeCLI service                      │
 │ DAE (Engine) — D4 compiler, plan nodes, schema, memory device,   │
 │          catalog device, application transactions, debugger      │
 │ Base — utilities, BOP serializer                                 │
 └──────┬──────────────────────┬────────────────────────┬───────────┘
   catalog store          devices (D4 objects)      D4 libraries
   SQLite│MSSQL│PG         Memory, Simple, MSSQL,    libraries/<Name>/
   (27 DAE* tables)       PGSQL, …                  .d4l + Documents/ + dll
```

Each box above is one or more assemblies; what each assembly holds, which project builds it, and that the engine runs without the server layer are all in [assemblies.md](architecture/assemblies.md).

## Sessions, processes, plans

A client connects and gets a session, a session starts processes, and a process prepares statements into plans and opens cursors over them, each with a remote counterpart: [sessions-processes-plans.md](architecture/sessions-processes-plans.md).

## How an error is reported

Where an error's position comes from, what source text it carries and how much, and everything that shows the two - the details string, the two client dialogs, the D4 operator that returns them and the fault that crosses the wire - and which error is reported when the cleanup after a failure fails too: [how-an-error-is-reported.md](architecture/how-an-error-is-reported.md).

## Value lifetime

Which values the garbage collector will not reclaim, who owns each one while it sits in a stack slot, a row or a list, and what releases it: [value-lifetime.md](architecture/value-lifetime.md). Who owns the value handed to a call's operand, which turns on the operand's modifier and on the node that produced the argument: [operand-ownership.md](architecture/operand-ownership.md).

## Catalog and catalog store

The catalog is the set of all schema objects, loaded lazily from the catalog store, which also holds the users, rights and settings that exist nowhere else; the store and the transactions that write it are in [catalog-and-store.md](architecture/catalog-and-store.md).

## Libraries and class loading

A library is a directory with a descriptor, documents and optionally assemblies; registering one loads those assemblies and reads the D4 class names they register, which is how D4 binds to C#: [libraries-and-class-loading.md](architecture/libraries-and-class-loading.md).

## Devices

A device translates the plan nodes it claims to support into a native command and leaves the rest to the engine; which devices ship, and what they build on, are in [devices.md](architecture/devices.md).

## Frontend: from schema to screen

The server derives a form document from a query expression and a page type, a customization merges a delta onto it, and the client deserializes the result into a node tree: [frontend.md](architecture/frontend.md).

## High-resolution displays

Both Windows programs draw at the display's real resolution rather than being stretched from 96 dots per inch. The client's half, and what a fixed number of dots in this code or in a form document means anywhere, are in [high-resolution.md](architecture/high-resolution.md); the development environment's, which uses a different scaling convention on purpose, is in [high-resolution-dataphoria.md](architecture/high-resolution-dataphoria.md).

## Hosting, protocol, discovery

What loads an instance and serves it: three WCF services on one binary-over-TCP binding, the CoreWCF hosts and the host program around them, the shutdown order and the contract declarations - [hosting-protocol-discovery.md](architecture/hosting-protocol-discovery.md). What protects those connections where an instance is configured for it - the one binding element each side adds, the certificate out of the computer's store, the three client surfaces and the refusal to serve without one - is [transport-security.md](architecture/transport-security.md).

## Command-line tools

The programs a deployment runs from a prompt: the four 3.1 executables, kept with their names and switches, and `dataphor`, the one tool new commands are added to - with the two ways any of them reaches a server and the exit codes a script reads - [command-line-tools.md](architecture/command-line-tools.md).

## On disk

Where the binaries, the shipped libraries, the instance list, the catalog store file, the per-instance data and the client aliases live: [on-disk.md](architecture/on-disk.md).

## What is alive

Which projects are in use, which work but are lightly used, which are parked under `legacy/` and not built, and what the port removed: [what-is-alive.md](architecture/what-is-alive.md).

## Third-party code in the tree

The third-party libraries and binaries the tree carries, where each one lives and which version it is now: [third-party-code.md](architecture/third-party-code.md).
