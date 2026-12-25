EXECUTE create table "ReplacedSort"
(
	"K" integer not null, 
	"V" integer not null
);
EXECUTE create unique clustered index "UIDX_ReplacedSort_K" on "ReplacedSort"("K");
