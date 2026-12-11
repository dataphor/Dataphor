EXECUTE create table "CreateFromKeyless"
(
	"PID" integer not null, 
	"PPayload" image not null
);
EXECUTE create unique clustered index "UIDX_CreateFromKeyless_PID" on "CreateFromKeyless"("PID");
