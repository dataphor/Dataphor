select 
	"T1"."ID" as "ID", "T1"."Flag" as "Flag", "T1"."Amount" as "Amount", "T1"."Note" as "Note", "T1"."Stamp" as "Stamp", "T1"."Calendar" as "Calendar", "T1"."Clock" as "Clock", "T1"."Identifier" as "Identifier", "T1"."Payload" as "Payload", "T1"."Price" as "Price", DatePart(hh,"T1"."Clock") as "H", Convert(varchar, "T1"."Clock") as "S", dbo.DAE_DTWriteHour("T1"."Clock", "T1"."ID") as "W", dbo.DAE_DTTimePart("T1"."Stamp") as "T", Cast("T1"."Note" as datetime) as "V"
	from "AllTypes" as "T1" 
order by "ID" asc
option (fast 1);
