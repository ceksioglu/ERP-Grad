# Migrations

Every schema change is a new file here: `NNNN-<what>.sql`, starting at `0001`. Don't edit the files in `database/schema`: the migrator runs each file only once, so databases that are already built would never get the change. The one exception is `schema/08-auth.sql`, a new file the foundation adds for login.

- Claim the number in your pull request, so two people don't take the same one.
- Never edit a file once it's on `main`; fix it with a new one.
- Add its `\ir migrations/NNNN-<what>.sql` line to `database/install.sql`, after the last schema or migration line. A unit test checks that `install.sql` and the migrator list the same files in the same order.
- The migrator runs each file once, in its own transaction, and records it in `public.schema_versions`.
