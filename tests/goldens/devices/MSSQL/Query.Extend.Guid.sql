select 
	"T1"."ID" as "ID", "T1"."Flag" as "Flag", "T1"."Amount" as "Amount", "T1"."Note" as "Note", "T1"."Stamp" as "Stamp", "T1"."Calendar" as "Calendar", "T1"."Clock" as "Clock", "T1"."Identifier" as "Identifier", "T1"."Payload" as "Payload", "T1"."Price" as "Price", Convert(varchar(36), Lower("T1"."Identifier")) as "RV", Convert(varchar(36), Lower("T1"."Identifier")) as "TS", ('Object_' + Replace(Lower("T1"."Identifier"), '-', '_')) as "NG", "T1"."Note" as "GS", Convert(UniqueIdentifier, "T1"."Note") as "GA", "T1"."Note" as "GW"
	from "AllTypes" as "T1" 
order by "ID" asc
option (fast 1);
