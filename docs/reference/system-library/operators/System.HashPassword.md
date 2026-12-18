# System.HashPassword

**Declarations**

```d4
create operator .System.HashPassword(const APassword : System.String) : System.String
 class "System.SystemHashPasswordNode"
    static tags
    { 
        
        DAE.IsRemotable = "False", 
        DAE.IsDeterministic = "False", 
        DAE.IsRepeatable = "False"
    };
```

**Remarks**

Returns the stored form of an account's login password: a one-way hash that the password cannot be recovered from. It is what [System.CreateUserWithEncryptedPassword](System.CreateUserWithEncryptedPassword.md) and [System.SetEncryptedPassword](System.SetEncryptedPassword.md) take, and apart from the empty string - which is the stored form of no password, and which this operator returns for the empty password - it is the only value either of them accepts.

Every call returns a different value for the same password, a fresh random salt going into each one, so two accounts with the same password do not have the same stored value and a stored value cannot be used to recognize a password. The password is hashed exactly as it was given, so a password is matched with regard to case.

[System.EncryptPassword](System.EncryptPassword.md) is not interchangeable with this operator. That one is recoverable, and is how a device user's or a server link user's password is produced - each of which the server has to be able to send to a back end; it seals the value under a key belonging to the producing instance alone. A value it returns is not one any login will match, and the two operators above refuse it.

**Using System.HashPassword**

```d4
CreateUserWithEncryptedPassword
(
  "JS1",
  "JohnSmith1",
  HashPassword("Password")
);

DropUser("JS1");
```

**See Also**

[Administration, Security](../../../users-guide/security.md) \| [Catalog Object Security](../../../developers-guide/d4-catalog.md#security) \| [Catalog Element Security](../../../developers-guide/d4-catalog.md#security-1) \| [System.ChangePassword](System.ChangePassword.md) \| [System.CreateUser](System.CreateUser.md) \| [System.CreateUserWithEncryptedPassword](System.CreateUserWithEncryptedPassword.md) \| [System.DropUser](System.DropUser.md) \| [System.EncryptPassword](System.EncryptPassword.md) \| [System.SetEncryptedPassword](System.SetEncryptedPassword.md) \| [System.SetPassword](System.SetPassword.md)
