select 
	"T1"."ID" as "ID", "T1"."Name" as "Name", "T1"."Nickname" as "Nickname", "T1"."Salary" as "Salary", "T1"."HireDate" as "HireDate", "T3"."Department_ID" as "Department_ID", "T3"."DepartmentName" as "DepartmentName", "T5"."LedgerNote" as "LedgerNote", "T5"."LedgerAmount" as "LedgerAmount"
	from "Employee" as "T1" 
		right outer join (select 
			"T2"."ID" as "Department_ID", "T2"."Name" as "DepartmentName"
			from "Department" as "T2" ) as "T3" on ("T1"."Department_ID" = "T3"."Department_ID")
		left outer join (select 
			"T4"."ID" as "Department_ID", "T4"."Note" as "LedgerNote", "T4"."Amount" as "LedgerAmount"
			from "Ledger" as "T4" ) as "T5" on ("T3"."Department_ID" = "T5"."Department_ID")
order by "ID" asc
option (fast 1);
