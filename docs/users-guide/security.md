# Security

## Summary

The Dataphor Server provides a complete role-based security model for controlling access to the applications and resources defined in the server. In addition to allowing access control to objects defined in the system catalog, the security system allows developers to define application-specific rights that are managed in the same way. This allows a flexible and powerful security model that applications can not only extend, but query to dynamically control user interface appearance based on security context.

This chapter describes that model. What the model does *not* cover - the network between a client and the server, the form in which the server stores a password, the two accounts no right constrains, and what the shipped libraries grant by default - is in [Security Posture](security-posture.md), with what an administrator can do about each.

## Security Primitives

There are three basic primitives in the Dataphor security model:

- [Users](#users)
- [Rights](#rights)
- [Roles](#roles)

In general, rights and roles will be defined by the application developer as part of the application. Ideally, roles will be made up of non-overlapping groups of rights. Users can then be assigned to be members of the appropriate set of roles by the system administrator. The following sections discuss each type of object in detail.

### Users

A user is the basic unit of authentication in the Dataphor Server. There are two system-defined users: *System* and *Admin*. The System user is used by the Dataphor Server to perform system-level functions. Only the Dataphor Server can login as the System user. The Admin user is the central administrative user for the Dataphor Server. It is not possible to revoke any right from the System or Admin users. For this reason, care should be taken to guard access to the Admin user, as anyone logging in with that user will have unrestricted access to the objects in the Dataphor Server.

### Rights

A right is the basic unit of permission in the Dataphor Server. Any operation which must be protected has an associated right. Rights are then assigned to users and roles to allow users access to the various objects and functions of the Dataphor Server. A right can be granted or revoked, and a right assignment can be reverted. The Dataphor Server defines several system rights which protect basic operations such as DDL statements. Whenever a catalog object is created, the rights necessary to protect operations on that object are also created. For example, creating a table creates select, insert, update, and delete rights for that table, as well as alter and drop rights. Although rights are not catalog objects *per se*, they are part of the library in which they were defined.

The Dataphor Server defines the following system rights that are not associated with any catalog object:

**`System.CreateType`**  
Protects invocation of the create type statement.

**`System.CreateTable`**  
Protects invocation of the create table statement.

**`System.CreateView`**  
Protects invocation of the create view statement.

**`System.CreateOperator`**  
Protects invocation of the create operator and create aggregate operator statements.

**`System.CreateDevice`**  
Protects invocation of the create device statement.

**`System.CreateServer`**  
Protects invocation of the create server statement, which defines a server link — a catalog object naming another Dataphor server that this server connects to over the network.

**`System.CreateConstraint`**  
Protects invocation of the create constraint statement.

**`System.CreateReference`**  
Protects invocation of the create reference statement.

**`System.CreateRole`**  
Protects invocation of the create role statement.

**`System.CreateRight`**  
Protects invocation of the create right statement.

**`System.CreateUser`**  
Protects the creation of users.

**`System.AlterUser`**  
Protects the administration of users.

**`System.DropUser`**  
Protects the deletion of users.

**`System.MaintainSystemDeviceUsers`**  
Protects maintenance of the system device user mapping for devices. Without this right, a user cannot specify the device-specific credentials for the system user for a given device.

**`System.MaintainUserSessions`**  
Protects configuration of user sessions through the System.Sessions and System.Processes catalog tables.

**`System.HostImplementation`**  
Protects the use of host implementation structures. Without this right, a user cannot specify that a given D4 structure is implemented by a specified host implementation structure.

#### The two rights that used to be missing

`System.CreateServer` and `System.CreateRight` were checked by the compiler and created by no server until this release. A right that is not in the catalog is *implicitly granted* — the catalog store answers granted for a right it cannot find, so that objects the server creates only in its own cache are never refused — so both statements were open to every account, and no right assignment could close them, there being no right object to revoke.

A new catalog now creates both and grants both to the role `System.User`, which `CreateUser` puts every account into. **So nothing an application does today changes**: every account still runs both statements, exactly as it did when the rights were missing. What is new is that an administrator can now take either away.

A site whose server is reachable by accounts it does not trust should do that. `System.CreateServer` is the one that reaches the network: an account that can define a server link can make the server open an outbound connection to a host and port of its own choosing — through `EvaluateOn` or `ExecuteOn`, both of which are themselves granted to `System.User`.

```d4
RevokeRightFromRole('System.CreateServer', 'System.User');
RevokeRightFromRole('System.CreateRight', 'System.User');
```

Weigh the second one first: an application that defines its own rights at run time runs `create right`, and defining application rights is something this chapter's summary invites applications to do. Work out which accounts need each statement and grant it back to them in the same sitting — `GrantRightToUser` or `GrantRightToRole`.

**A catalog created before this release does not have the two rights at all**, and both statements stay open on it. The rights are created on a server's first start for a given catalog store and on no later start, so an upgraded instance never gains them. Create them by hand, once, as an administrator:

```d4
create right System.CreateServer;
create right System.CreateRight;
GrantRightToRole('System.CreateServer', 'System.User');
GrantRightToRole('System.CreateRight', 'System.User');
```

That leaves the catalog as a new one: both rights present and granted to every account, and either revocable. Leave out the grants to close a statement straight away instead — but then the caution above applies, because the account that was running the statement yesterday is refused today.

### Roles

A role is a group of right assignments in the Dataphor Server. The Dataphor Server defines several system roles which it uses to manage basic system rights. Users can be assigned to any number of roles. When a user is a member of a role, the right assignments in that role are applied to the user. A role is a catalog object with rights and ownership.

The Dataphor Server and the shipped libraries define the following roles (measured 2026-12-01 on a catalog with `Frontend`, `System.Platform`, `System.Internet`, `System.Integration` and `Security` registered):

- `System.User`
- `System.CatalogUser`
- `Frontend.User`
- `Frontend.Developer`
- `System.Platform.PlatformUser`
- `Security.SecurityUser`

There is no `System.Admin` role. `Admin` is a *user*, and the section below says why no role is needed to give it anything.

### Who a grant to a role reaches

The list above does not say how many accounts are in each role, and that is what decides what a grant actually opens. On a catalog as created, one role has every account in it and the rest have none:

| Role | Members on a new catalog | What it holds |
|---|---|---|
| `System.User` | **every account** | What the engine and most libraries grant for ordinary use. `CreateUser` and `CreateUserWithEncryptedPassword` add each account to this role as they create it, so there is no such thing as an account outside it. |
| `System.CatalogUser` | none | The catalog-administration surface — 153 grants in the engine's own catalog script: user and role administration (`CreateUser`, `SetPassword`, `CreateRole`, `GrantRightToRole`, `AddUserToRole`), library registration, attachment and detachment, the server's settings and its logs, and read and write on the catalog device. |
| `System.Platform.PlatformUser` | none | Every grant in the `System.Platform` library — the server's files, directories, drives and child processes. |
| `Security.SecurityUser` | none | The account-administration table views and forms the `Security` library adds. |
| `Frontend.User`, `Frontend.Developer` | none | The `Frontend` library's own grants: its catalog tables for ordinary use, and library registration and the debugger operators for development. |

So **a grant to `System.User` is a grant to every account**, and a grant to any other role reaches nobody until an administrator puts an account in it — with `AddUserToRole('<account>', '<role>')`, or through the **Roles...** button on the `Security` library's Manage Users form (`Form('Security', 'UserBrowse')`).

Three consequences are worth stating outright.

**`role User` in a library's script does not always mean `System.User`.** A role name is resolved along the library's name resolution path, nearest library first, so a library that defines a `User` role of its own captures the name. `Frontend` creates `Frontend.User`, and every `grant … to role User` in its scripts therefore grants to that empty role rather than to the one every account joins. A library that defines no `User` role of its own — `System.Internet` and `System.Integration` below — gets `System.User`, and its grants are open to everybody. So when reading a register script, check first whether the library creates a role called `User`.

**Every statement here is about the accounts an administrator creates.** `Admin` and `System` are outside the right system: a right check answers granted for both whatever the grants say, which is the same rule as "it is not possible to revoke any right from the System or Admin users" above. No grant table on this page constrains either of them, which is why guarding access to `Admin` matters more than any grant on this page does.

**`System.HostImplementation` is granted to no role**, so no ordinary account has it — only `Admin`, `System` and its owner. That is what keeps a class a library's assembly registers out of an ordinary account's reach when no shipped operator exposes it: without this right an account cannot write a `create operator … class "…"` of its own, so the host implementations it can reach are exactly the ones some library already declared an operator for. It is also why the operators a library grants are the whole of what its assembly offers an ordinary account.

### Default rights in the libraries that reach outside the server

Three shipped libraries are worth reading as a worked example, because they reach past the database and they do not agree on how open to be. Measured 2026-12-01 from each library's own register and upgrade scripts and confirmed against a running server:

| Library | What it can reach | Granted to | Open to an ordinary account? |
|---|---|---|---|
| [`System.Platform`](../reference/libraries/System.Platform.md) | the server's file system, directories, drives and child processes, including `PlatformExecute` with a user name, password and domain | `System.Platform.PlatformUser` | **No.** That role has no members, so every operator in the library is closed until an administrator opens it. |
| [`System.Internet`](../reference/libraries/System.Internet.md) | outbound network: `SendEmail`, `HTTP`, `PostHTTP` and nine FTP operators | `System.User` | **Yes.** Every account can send mail and make the server fetch from and post to a URL or an FTP site. |
| [`System.Integration`](../reference/libraries/System.Integration.md) | nothing outside the server: `Copy` and `Insert` move rows between D4 expressions | `System.User` | Yes, and nothing follows from it — there is no outside reach to open. |

So the file and process surface is closed by default and the network surface is open by default. That asymmetry is not a decision anyone took; it is what the libraries have always done. Revoking a grant a shipped library has always made would stop an application that uses the operator today, with no warning an administrator could act on, so these grants stay as they are until a release is allowed to change a default. Each library's own reference page carries the same table for that library.

These statements describe a catalog built from the current registration scripts, which is the supported route: catalogs are rebuilt from scripts rather than migrated (`docs/modernization-plan.md`, section *WS4 Catalog store*, in the Dataphor repository). They are not a description of a catalog upgraded in place from an older version: the shipped libraries carry no upgrade scripts, and `UpgradeLibrary` records the descriptor version whether or not a script ran (`docs/architecture/libraries-and-class-loading.md` in the repository, under *Upgrading a library*), so an in-place upgrade does not acquire the objects a later registration script added — `System.Internet`'s nine FTP operators among them. In-place upgrade of an existing catalog is not supported.

`Security` shows both the pattern a library should follow and the one deliberate exception to it: it defines `Security.SecurityUser` for the administration forms it adds and puts nobody in it, and it grants exactly one object to `System.User` — the `ChangePassword` form, which lets an account change its own password.

To find out what one account can actually do, ask the server rather than reading scripts: `UserHasRight('<account>', '<right name>')` answers for a single right, and the `UserRights` and `RoleRights` views in the `Security` library present the same answer as a table.

## Security Management

Management of users in the Dataphor Server is controlled through the security rights for creating, altering and dropping users, as well as the execute rights for the various security management operators.

The following operations are available to any given user of the Dataphor Server:

- Create, Alter and Drop users, so long as the appropriate rights have been granted.
- Manage right assignments in all roles owned by the user.
- Manage all catalog objects owned by the user.

## Catalog Object Ownership

Catalog object ownership specifies which user is responsible for managing a particular object. Whenever a catalog object is created it is owned by the user that created it. All rights for the object are implicitly granted to the owner of the object. The owner of an object can be changed using the SetObjectOwner operator.

## Determination of Rights

All rights for a given object are implicitly granted to the owner of the object. For example, the owner of a table can perform any operation against that table. Whether or not a given user has been granted a right is determined by the following rules:

- If the user has an explicit assignment for the right, the right is granted or revoked according to the right assignment.
- If the roles which the user is a member of have an explicit assignment for the right, the right is granted or revoked according to the most restrictive right assignment of any role.
- If the user is the owner of the right, or the catalog object the right is associated with, the right is considered granted.

According to these rules, the following points can be made:

- An explicit right assignment for the user will override any right assignment made on any role that the user is a member of.
- If the roles that a user is a member of result in multiple assignments for the same right, the most restrictive right assignment is used.
- It is possible to revoke the rights for an object that a given user owns by using an explicit right assignment.

Rights determination is a compile-time function of the Dataphor Server. This means that rights determination takes place when an object is created, not when it is accessed. For example, if a view is created which accesses a table that the user creating the view has access to, and access permissions for the view are subsequently granted to a user that does not have access to the table, the view will still function correctly. In other words, operators and views provide an abstraction over the security mechanism of the Dataphor Server.

Note also that this means that execute rights for event handlers do not need to be granted, so long as the appropriate modification right has been granted for the table in question, the event handler is considered part of the table definition for the purposes of security management.

A right that is taken away later does not affect the operators and views its holder has already created: they go on working for everyone who is allowed to use them, their owner included. A user who can no longer read a table can therefore still read it through an operator or a view they created while they could. None of this applies to D4 text that an operator runs with `Evaluate` or `Execute`: the rights that text needs are checked each time it runs, and against the user who called the operator, not against its owner.

A view does not stand in for rights to the device that stores the table. A user who queries a view needs their own `Read` right on the device that holds the table behind it, and their own `Write` right on that device to change data through the view.

To stop such a view or operator from being used, drop it. To keep it for some users only, revoke the right to use it from the others, and if its owner is one of those, make another user the owner with `SetObjectOwner`. That operator takes the catalog name of the object, which for an operator is the `Name` column of the `Operators` table and not the name it was declared with.

## Catalog Object Rights

Whenever a catalog object is created in the DAE, an appropriate set of rights is also created to protect access to the object. The rights created for each object type are as follows:

**Type**  
Alter, Drop

**Operator**  
Alter, Drop, Execute

**Table or View**  
Alter, Drop, Select, Insert, Update, Delete

**Device**  
Alter, Drop, Read, Write, CreateStore, AlterStore, DropStore, Reconcile, MaintainUsers

**Constraint**  
Alter, Drop

**Reference**  
Alter, Drop

**Role**  
Alter, Drop

The created right is named by concatenating the name of the object with the name of the right. For example, a table named Employee will have a right named EmployeeSelect.

**An operator's rights are named for the catalog it was created in.** An operator's catalog name carries the identifier the server gave it, so an operator declared as `MyOperator` is named `MyOperator0000002222` and its execute right `MyOperator0000002222Execute` - and the same declaration in another catalog, or in the same catalog rebuilt from its scripts, gets a different number. The name is therefore specific to one catalog, and a server-state script does not use it: for a right that belongs to a catalog object, the script writes a grant or revoke naming the object (`revoke { Execute } on .MyLibrary.MyOperator(const System.Integer) from role .MyLibrary.Reporters`), which the replaying catalog resolves to its own name for that right. So the grants and revokes a role or an account has on an operator survive a rebuild, and nothing has to be re-applied by hand. The consequence to plan for is the other way round: a replay stops, naming the statement, where the object a right assignment is about has not been created yet. Register the libraries and replay their per-library exports before the server-state script, which is the order [`dataphor catalog rebuild`](command-line-tools.md#dataphor-catalog-rebuild) uses. Measured 2026-12-07.

## Managing Security

The Dataphor Server exposes all the functionality for managing the security system through the Security API. The D4 language then includes several shorthands for various calls in this API, and finally, the Dataphoria environment exposes the functionality visually using the Security library.

For information on the Security API, refer to [Security Operators](../reference/system-library/operators/System.SecurityOperators.md) in the System Library Reference.

For information on the Security statements of D4, refer to [Security](../developers-guide/d4-catalog.md#security-1) in the Dataphor Developer’s Guide.
