select 
	"T1"."ID" as "ID", "T1"."Name" as "Name", "T1"."Nickname" as "Nickname", "T1"."Salary" as "Salary", "T1"."HireDate" as "HireDate", "T1"."Department_ID" as "Department_ID"
	from "Employee" as "T1" 
	where ((case when Upper("T1"."Name") = Upper('alphora') then 0 when Upper("T1"."Name") < Upper('alphora') then -1 when Upper("T1"."Name") > Upper('alphora') then 1 else null end) = 0)
order by "ID" asc
option (fast 1);
