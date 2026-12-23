# Migrations

Every schema change is a new file here: `NNNN-<what>.sql`, starting at `0001`. Don't edit the files in `database/schema`: the migrator runs each file only once, so databases that are already built would never get the change. The last files added there were the foundation's `07-api.sql` and `08-auth.sql`.

- Claim the number in your pull request, so two people don't take the same one.
- Never edit a file once it's on `main`; fix it with a new one.
- Add its `\ir migrations/NNNN-<what>.sql` line to `database/install.sql`, after the last schema or migration line. A unit test checks that `install.sql` and the migrator list the same files in the same order.
- The migrator runs each file once, in its own transaction, and records it in `public.schema_versions`.

## Upgrading a database with serial-numbered items (0008 and 0009)

A new database needs nothing. For one that already has data, run `psql -d erp -f database/checks/serial-numbers.sql` first. It only reads, and lists five things:

1. **Serial-numbered and purchasable.** Migration 0008 stops on these. Decide which one the item really is and switch the other off: *purchasable* on the item itself, or *serial-numbered*, which the API refuses once the item has been used (CORE-11).
2. **Serial-numbered materials.** They can't be issued to production any more. Make a new BOM revision without them.
3. **Stock and serial numbers that disagree.**
   - *More stock than units:* some of it has no serial number, and can't be shipped or moved. Write that stock off with a stock count **before** upgrading, because the new version refuses to count these items, then receive it from a production order, which gives each unit its serial number.
   - *More units than stock:* some left without being marked. Find each one's shipment and set both on the unit: `status = 'SHIPPED'` and `shipment_id`.
4. **Units at more than one location.** Migration 0009 doesn't guess which is where. Until somebody records a unit's location with `PUT /api/item-units/{id}/location`, it can't be shipped or moved; `GET /api/item-units?withoutLocation=true` lists them.
5. **Units whose production receipt isn't known.** Migration 0009 links a unit to its receipt only when its order has exactly one, and doesn't guess otherwise. It stops nothing: these units ship and move like the others, and only where they came from stays empty. If the papers show it, set `production_receipt_id` on the unit.

Transfers from before 0009 have no list of the units they moved, so they can't be reversed. Make a new transfer the other way.

## Upgrading a database with production plans (0011)

Nothing to do. Older versions kept two totals by older rules, and 0011 recalculates both from the plans and production orders:

- **A plan line's assigned quantity:** an order completed with less than planned now takes up only what it received (MFG-10). An approved plan can then have room for another order.
- **A customer order line's planned quantity:** a closed plan now covers only what it made (MFG-8), so the rest can be planned again.

Until 0011 has run, `database/tests/consistency-checks.sql` lists these lines as inconsistent.
