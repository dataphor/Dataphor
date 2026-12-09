# System.Internet

This chapter provides reference material for working with and understanding the Dataphor System.Internet Library.

## Definition

The following information describes the definition of the System.Internet library.

**Version**

3.0.0.0

**Requisites**

| Name   | Version |
|--------|---------|
| System | \*      |

**System.Internet Files**

| Name                | Is Assembly |
|---------------------|-------------|
| System.Internet.dll | True        |
| Newtonsoft.Json.dll | False       |

### Registered Assemblies

The following lists the assemblies registered in the System.Internet Library.

System.Internet

## Default rights

Every `grant` in this library's register script names `role User`. The library defines no role of its own, so that name resolves to `System.User` — the role **every account joins as it is created** — and the library's outward-reaching operators are therefore open to every ordinary account on a catalog as shipped.

| What it reaches | Objects | Granted to | Open to an ordinary account? |
|---|---|---|---|
| outbound network | `SendEmail` (three overloads), `HTTP`, `PostHTTP`, and the nine FTP operators `FTPDownloadBinary`, `FTPDownloadText`, `FTPUploadBinary`, `FTPUploadText`, `FTPList`, `FTPRename`, `FTPDeleteFile`, `FTPMakeDirectory` and `FTPRemoveDirectory` | `System.User` | **yes** |
| nothing outside the server | the HTML, URL and Base64 encoding operators; the `XML…` tables and `LoadXML`/`SaveXML` | `System.User` | yes |
| the server's own table variables | `Get`, `GetByKey`, `Post`, `Put`, `Patch` and `Delete`, which read and write a table variable named at compile time | nobody | no — granted to no role, so only `Admin`, `System` and the owner |
| nothing outside the server | the `Dynamic` JSON type and its operators, registered by `Documents/Register.d4` | nobody | no, for the same reason |

Measured 2026-12-01 from the register and upgrade scripts and against a server started from these sources: an account created with `CreateUser` can call `HTTP` and `FTPList` — each fails on the connection, not on a right — and is refused `Get`.

These grants are **deliberately left as they are**, and the note at the top of `Documents/Register.d4` says so at the site: revoking a grant this library has always made would stop an application that uses the operator today, with no warning and no error anyone could act on. An administrator who needs the network surface closed on a particular installation revokes it per account with `RevokeRightFromUser`, which [takes precedence over a role's assignment](../../users-guide/security.md#determination-of-rights), or from the role itself with `RevokeRightFromRole`.

[Who a grant to a role reaches](../../users-guide/security.md#who-a-grant-to-a-role-reaches) in the User's Guide puts this beside `System.Platform`, which grants the same kind of capability to a role nobody is in.

**See Also**

[Libraries](README.md) | [Working With Libraries](../../developers-guide/working-with-libraries.md) | [Security](../../users-guide/security.md)
