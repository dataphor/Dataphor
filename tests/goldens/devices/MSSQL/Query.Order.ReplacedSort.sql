select 
	"T1"."K" as "K", "T1"."V" as "V"
	from "ReplacedSort" as "T1" 
order by "K" asc
option (fast 1);
