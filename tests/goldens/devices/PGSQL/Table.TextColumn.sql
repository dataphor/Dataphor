EXECUTE create table "TextColumn"
(
	"ID" integer not null, 
	"Note" text not null
);
EXECUTE create unique index "UIDX_TextColumn_ID" on "TextColumn"("ID");
