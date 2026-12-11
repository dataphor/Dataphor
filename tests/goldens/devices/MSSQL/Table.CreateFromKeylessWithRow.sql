EXECUTE create table "CreateFromKeylessWithRow"
(
	"PID" integer not null, 
	"PPayload" image not null
);
EXECUTE create unique clustered index "UIDX_CreateFromKeylessWithRow_PID" on "CreateFromKeylessWithRow"("PID");
OPEN select 
	case when not(exists((select 
		*
		from "CreateFromKeylessWithRow" as "T1" (updlock)
		where ("T1"."PID" = @P1)))) then 1 else 0 end as "dummy1"
	from (select 
		0 as "dummy1") as "dummy1";
PARAMETERS @P1 : Integer(4)
EXECUTE insert into "CreateFromKeylessWithRow"("PID", "PPayload")
	values(@P0, @P1);
PARAMETERS @P0 : Integer(4), @P1 : Binary
