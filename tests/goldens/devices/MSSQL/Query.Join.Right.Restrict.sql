select 
	"T1"."ID" as "ID", "T1"."Name" as "Name", "T1"."Nickname" as "Nickname", "T1"."Salary" as "Salary", "T1"."HireDate" as "HireDate", "T3"."Department_ID" as "Department_ID", "T3"."DepartmentName" as "DepartmentName"
	from "Employee" as "T1" 
		right outer join (select 
			"T2"."ID" as "Department_ID", "T2"."Name" as "DepartmentName"
			from "Department" as "T2" ) as "T3" on ("T1"."Department_ID" = "T3"."Department_ID")
	where ("T3"."Department_ID" = 1)
order by "ID" asc
option (fast 1);
