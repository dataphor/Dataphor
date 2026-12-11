select 
	"T1"."ID" as "ID", "T1"."Flag" as "Flag", "T1"."Amount" as "Amount", "T1"."Note" as "Note", "T1"."Stamp" as "Stamp", "T1"."Calendar" as "Calendar", "T1"."Clock" as "Clock", "T1"."Identifier" as "Identifier", "T1"."Payload" as "Payload", "T1"."Price" as "Price", date_part('h', "T1"."Clock") as "H", to_char("T1"."Clock", 'FMHH12:MI:SS AM') as "S", (("T1"."Clock") + (("T1"."ID" - date_part('h', "T1"."Clock")) || ' h')::interval) as "W", (("T1"."Stamp")::time) as "T", ("T1"."Note")::time as "V", to_char("T1"."Clock", 'FMHH12:MI:SS AM') as "TC", ("T1"."Stamp")::varchar as "RS", ("T1"."Stamp")::varchar as "TS", substr(("T1"."Calendar")::varchar, 1, 10) as "RD", ("T1"."Calendar")::date::varchar as "TD"
	from "AllTypes" as "T1"
order by "ID" asc;
