select 
	"T1"."ID" as "ID", "T1"."Flag" as "Flag", "T1"."Amount" as "Amount", "T1"."Note" as "Note", "T1"."Stamp" as "Stamp", "T1"."Calendar" as "Calendar", "T1"."Clock" as "Clock", "T1"."Identifier" as "Identifier", "T1"."Payload" as "Payload", "T1"."Price" as "Price", ("T1"."Identifier")::varchar as "RV", ("T1"."Identifier")::varchar as "TS", ('Object_' || Replace(("T1"."Identifier")::varchar, '-', '_')) as "NG", ("T1"."Note")::uuid as "GS", ("T1"."Note")::uuid as "GA", ("T1"."Note")::uuid as "GW"
	from "AllTypes" as "T1"
order by "ID" asc;
