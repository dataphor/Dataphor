EXECUTE create table "Unbounded"
(
	"ID" integer not null, 
	"Note" character varying not null
);
EXECUTE create unique index "UIDX_Unbounded_ID" on "Unbounded"("ID");
