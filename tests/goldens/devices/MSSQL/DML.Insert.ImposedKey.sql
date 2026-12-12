EXECUTE create table "ImposedKey"
(
	"ID" integer not null, 
	"Note" nvarchar(10) not null
);
EXECUTE create unique clustered index "UIDX_ImposedKey_ID_Note" on "ImposedKey"("ID", "Note");
OPEN select 
	case when not(exists((select 
		distinct *
		from "ImposedKey" as "T1" (updlock)
		where (("T1"."ID" = @P1) and ("T1"."Note" = @P2))))) then 1 else 0 end as "dummy1"
	from (select 
		0 as "dummy1") as "dummy1";
PARAMETERS @P1 : Integer(4), @P2 : String(20)
EXECUTE insert into "ImposedKey"("ID", "Note")
	values(@P0, @P1);
PARAMETERS @P0 : Integer(4), @P1 : String(10)
