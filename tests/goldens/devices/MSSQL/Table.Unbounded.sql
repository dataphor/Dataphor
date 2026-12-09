EXECUTE create table "Unbounded"
(
	"ID" integer not null, 
	"Note" nvarchar(max) not null
);
EXECUTE create unique clustered index "UIDX_Unbounded_ID" on "Unbounded"("ID");
