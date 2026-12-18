# System.Diagnostics.GetErrorDescription

**Declarations**

```d4
create operator .System.Diagnostics.GetErrorDescription(const AValue : System.Error) : System.String
 class "System.SystemGetErrorDescriptionNode";
```

**Remarks**

`GetErrorDescription` returns a detailed description of the specified error, `AValue`, and inner errors recursively, starting at deepest error.

**Using System.Diagnostics.GetErrorDescription**

```d4
create operator Divide
(
 const ANumerator : Integer, const ADenominator : Integer
) : String
begin
 try  result := ToString(ANumerator / ADenominator);
 except
  on LError : Error do
  begin   try
    raise Error("User",500000,"This is my error",LError);
   except
    on L2Error : Error do
     result := GetErrorDescription(L2Error);
   end;
  end;
 end;
end;

select Divide(1,0);
drop operator Divide(Integer, Integer);
```

```text
Attempted to divide by zero.
Runtime error: Attempted to divide by zero.
    Exception occurred while executing the following code: (ANumerator / ADenominator)

This is my error
```

NOTE: accepted tradeoff - the sample output above was captured from a 3.x build and is not brought up to date here. It shows source paths from the machine that produced it and parameter lists the engine no longer has, and, since 4.0, a run-time error's details carry the code under a "Source:" heading appended to the error's own details rather than the line "Exception occurred while executing the following code:" shown here. Correcting that one line would leave the rest of the block looking current; revisit by regenerating the whole example against a running 4.0 instance.

**See Also**

[System.Diagnostics.GetDetailedErrorDecsription](System.Diagnostics.GetDetailedErrorDescription.md) \| [System.Diagnostics.LogError](System.Diagnostics.LogError.md) \| [System.Diagnostics.LogMessage](System.Diagnostics.LogMessage.md) \| [System.Error](System.Error.md)
