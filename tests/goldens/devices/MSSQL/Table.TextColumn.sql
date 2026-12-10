EXECUTE create table "TextColumn"
(
	"ID" integer not null, 
	"Note" ntext not null
);
EXECUTE create unique clustered index "UIDX_TextColumn_ID" on "TextColumn"("ID");
