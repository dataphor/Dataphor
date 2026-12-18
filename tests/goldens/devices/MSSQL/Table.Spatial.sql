EXECUTE create table "Spatial"
(
	"ID" integer not null, 
	"Shape" geography not null, 
	"Outline" geometry null
);
EXECUTE create unique clustered index "UIDX_Spatial_ID" on "Spatial"("ID");
