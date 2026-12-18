select 
	"T1"."ID" as "ID", "T1"."Shape" as "Shape", "T1"."Outline" as "Outline", "T1"."Shape" as "ShapeBytes"
	from "Spatial" as "T1" 
order by "ID" asc
option (fast 1);
