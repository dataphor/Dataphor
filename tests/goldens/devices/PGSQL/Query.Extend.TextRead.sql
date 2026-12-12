select 
	"T1"."ID" as "ID", "T1"."Note" as "Note", "T1"."Note" as "S", char_length("T1"."Note") as "L"
	from "TextColumn" as "T1"
order by "ID" asc;
