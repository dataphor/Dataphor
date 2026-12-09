EXECUTE create table "Ledger"
(
	"ID" integer not null, 
	"Note" character varying(30) not null, 
	"Amount" decimal(28, 8) not null
);
EXECUTE create unique index "UIDX_Ledger_ID" on "Ledger"("ID");
