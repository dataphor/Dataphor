select 
	"T1"."ID" as "ID", "T1"."Name" as "Name", "T1"."Nickname" as "Nickname", "T1"."Salary" as "Salary", "T1"."HireDate" as "HireDate", "T1"."Department_ID" as "Department_ID", (cast((cast("T1"."Name" as nvarchar(max)) + ' ') as nvarchar(max)) + "T1"."Nickname") as "FullName"
	from "Employee" as "T1" 
order by "ID" asc
option (fast 1);
