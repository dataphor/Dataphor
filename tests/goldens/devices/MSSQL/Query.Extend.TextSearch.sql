select 
	"T1"."ID" as "ID", "T1"."Note" as "Note", (case when DataLength('x_y') = 0 then 1 else CharIndex('x_y', cast("T1"."Note" as nvarchar(max))) end - 1) as "P", (case when DataLength('x_y') = 0 then 1 else CharIndex('x_y', cast("T1"."Note" as nvarchar(max))) end - 1) as "I"
	from "TextColumn" as "T1" 
order by "ID" asc
option (fast 1);
