# System.EncryptPassword

**Declarations**

```d4
create operator .System.EncryptPassword(const APassword : System.String) : System.String
 class "System.SystemEncryptPasswordNode" static tags { DAE.IsRemotable = "False", DAE.IsDeterministic = "False" };
```

**Remarks**

Returns the stored form of a password the server has to be able to send to a back end - a device user's or a server link user's - and must therefore be able to recover.

The value is sealed under a key belonging to **this instance alone**, kept in a protected file beside the instance's catalog, so a value this operator returns can only be recovered by the instance that produced it. Another instance refuses it, saying that it was sealed elsewhere. A script that calls this operator is therefore portable between instances and one that carries a literal value it returned is not; a catalog rebuild on a second machine needs either the instance's key file carried with its instance directory, or each back-end password set again there.

The secret may be at most **116 bytes** long, which is what the catalog store's 200-character column leaves once the marker, the nonce and the authentication tag are in it; a longer one is refused rather than written.

It is **not** for an account's login password: that is stored as a one-way hash, produced by [System.HashPassword](System.HashPassword.md), and the operators that take a stored account password refuse what this operator returns. It is not for a device's own password either, which is a class attribute of the `create device` statement and is kept as written.

**Using System.EncryptPassword**

```d4
select EncryptPassword("MyPassword");
```

```text
$D4S1$L2zlnlFPP5U7r2H3jy0ePTf+cOeI1EzZLkgKN0wNjAm+Vo5nadM=
```

The value differs on every call, a fresh nonce going into each one, and differs between instances.

**See Also**

[Administration, Security](../../../users-guide/security.md) \| [Catalog Object Security](../../../developers-guide/d4-catalog.md#security) \| [Catalog Element Security](../../../developers-guide/d4-catalog.md#security-1) \| [System.ChangePassword](System.ChangePassword.md) \| [System.CreateUser](System.CreateUser.md) \| [System.DropUser](System.DropUser.md) \| [System.CreateDeviceUserWithEncryptedPassword](System.CreateDeviceUserWithEncryptedPassword.md) \| [System.CreateUserWithEncryptedPassword](System.CreateUserWithEncryptedPassword.md) \| [System.HashPassword](System.HashPassword.md) \| [System.SetPassword](System.SetPassword.md) \| [System.SetEncryptedPassword](System.SetEncryptedPassword.md)
