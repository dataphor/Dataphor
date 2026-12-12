select 
	"T1"."ID" as "ID", "T1"."Note" as "Note", cast("T1"."Note" as nvarchar(max)) as "S", (Len(cast("T1"."Note" as nvarchar(max)) + '.') - 1) as "L"
	from "TextColumn" as "T1" 
order by "ID" asc
option (fast 1);
