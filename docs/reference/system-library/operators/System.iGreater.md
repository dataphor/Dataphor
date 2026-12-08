# System.iGreater

**Declarations**

```d4
create operator .System.iGreater(const ALeftValue : System.Byte, const ARightValue : System.Byte) : System.Boolean
 class "System.ByteGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Short, const ARightValue : System.Short) : System.Boolean
 class "System.ShortGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Integer, const ARightValue : System.Integer) : System.Boolean
 class "System.IntegerGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Long, const ARightValue : System.Long) : System.Boolean
 class "System.LongGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Boolean, const ARightValue : System.Boolean) : System.Boolean
 class "System.BooleanGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Guid, const ARightValue : System.Guid) : System.Boolean
 class "System.GuidGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Decimal, const ARightValue : System.Decimal) : System.Boolean
 class "System.DecimalGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.String, const ARightValue : System.String) : System.Boolean
 class "System.StringGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.TimeSpan, const ARightValue : System.TimeSpan) : System.Boolean
 class "System.TimeSpanGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.DateTime, const ARightValue : System.DateTime) : System.Boolean
 class "System.DateTimeGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Date, const ARightValue : System.Date) : System.Boolean
 class "System.DateGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Time, const ARightValue : System.Time) : System.Boolean
 class "System.TimeGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Money, const ARightValue : System.Money) : System.Boolean
 class "System.MoneyGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Binary, const ARightValue : System.Binary) : System.Boolean
 class "System.BinaryGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Graphic, const ARightValue : System.Graphic) : System.Boolean
 class "System.BinaryGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.Name, const ARightValue : System.Name) : System.Boolean
 class "System.StringGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(ALeftValue : generic table, ARightValue : generic table) : System.Boolean
 class "System.TableGreaterNode" static tags { DAE.IsBuiltin = "True" };
create operator .System.iGreater(const ALeftValue : System.VersionNumber, const ARightValue : System.VersionNumber) : System.Boolean
 class "System.VersionNumberGreaterNode";
```

**Remarks**

`>` is the parser recognized symbol for `iGreater`. The greater than operator is a comparison operator. It looks at the left and right values and compares them. If the left value is greater than the right value, the operator returns true, otherwise it returns false. When the values are equal, the operator returns false.

**Using System.iGreater**

```d4
select Manager add { Manager_ID > Employee_ID Greater};
```

```text
Manager_ID Employee_ID Greater 
---------- ----------- ------- 
1          2           False   
1          3           False   
2          4           False   
2          6           False   
4          5           False
```

**See Also**

[Operator Precedence](../../../developers-guide/d4-language-elements.md#operator-precedence) \| [Table Comparison Operators](../../../developers-guide/d4-table-operators.md#comparison-operators)
