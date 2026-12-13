select 
	"T1"."ID" as "ID", "T1"."Note" as "Note", position('x_y' in "T1"."Note") - 1 as "P", position('x_y' in "T1"."Note") - 1 as "I"
	from "TextColumn" as "T1"
order by "ID" asc;
