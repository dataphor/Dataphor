select 
	"T6"."Department_ID" as "Department_ID", "T2"."LedgerNote" as "LedgerNote", "T2"."LedgerAmount" as "LedgerAmount", "T6"."ID" as "ID", "T6"."Name" as "Name", "T6"."Nickname" as "Nickname", "T6"."Salary" as "Salary", "T6"."HireDate" as "HireDate", "T6"."DepartmentName" as "DepartmentName"
	from (select 
		"T1"."ID" as "Department_ID", "T1"."Note" as "LedgerNote", "T1"."Amount" as "LedgerAmount"
		from "Ledger" as "T1" ) as "T2"
		right outer join (select 
			"T3"."ID" as "ID", "T3"."Name" as "Name", "T3"."Nickname" as "Nickname", "T3"."Salary" as "Salary", "T3"."HireDate" as "HireDate", "T5"."Department_ID" as "Department_ID", "T5"."DepartmentName" as "DepartmentName"
			from "Employee" as "T3" 
				right outer join (select 
					"T4"."ID" as "Department_ID", "T4"."Name" as "DepartmentName"
					from "Department" as "T4" ) as "T5" on ("T3"."Department_ID" = "T5"."Department_ID")) as "T6" on ("T2"."Department_ID" = "T6"."Department_ID")
order by "ID" asc
option (fast 1);
