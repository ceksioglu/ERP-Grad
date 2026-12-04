# ERP Grad: PR #6 local demonstration

This local integration is based on Can's shared PostgreSQL schema, at commit
`4697bf972b5a36088488fed2c0c0319482523775`. No existing database is migrated.
The overview links to three localhost screens, all using one temporary seeded
database. The screens are demos, not a deployed backend for all business cycles.

On macOS with Homebrew PostgreSQL 18, from the repository root:

```sh
PATH="$(brew --prefix postgresql@18)/bin:$PATH" bash ui/run-local-demo.sh
```

Open http://127.0.0.1:48900. Ctrl+C stops the server and temporary PostgreSQL instance.
Run with `--smoke` to check all eight routes, run the O2C repeat-shipment regression,
and verify database consistency before stopping. Use `--test-o2c` to run only the
shipment regression. Both modes use a fresh, isolated PostgreSQL database. The
regression checks sequential and synchronized concurrent replays through the HTTP
API, including the returned reference, stock, shipped total, and linked records.

- **H2R:** add an assignment, then transfer the same employee. The previous row
  retains its position and supervisor, ending the day before the new row starts.
- **Sales shipment:** post a confirmed order line, then retry the same request.
  The original reference is returned again, without a second stock movement.
- **Stock workflow:** receive 8 units, ship 5, and verify 3 remain. Posting the
  receipt again is safe. The receipt backend is a single accepted-line reference
  implementation; full inspection, multi-line entry and production use are out
  of scope. See `backend/p2p/README.md`.
