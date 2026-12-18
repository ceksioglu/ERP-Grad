"""Run against a disposable, seeded PostgreSQL 18 database (no database writes)."""
import csv
from datetime import datetime, timedelta
from io import StringIO
import os
from pathlib import Path
import socket
import subprocess
import sys
import time
import unittest
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import urlopen
from zoneinfo import ZoneInfo

HERE = Path(__file__).resolve().parent
READ_ONLY = "-c default_transaction_read_only=on"
MESSAGE = "Select a Monday between 2000 and 2099 in YYYY-MM-DD format"


def sql(week=None, *, settings=READ_ONLY):
    args = ["psql", "-X", "-w", "--csv", "-q"]
    if week is not None:
        args.extend(["-v", f"week_start={week}"])
    return subprocess.run(
        [*args, "-f", str(HERE / "weekly_sales.sql")],
        text=True, capture_output=True, timeout=8, check=False,
        env=dict(os.environ, PGOPTIONS=settings),
    )


class WeeklyReport(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            port = sock.getsockname()[1]
        cls.base = f"http://127.0.0.1:{port}/"
        cls.page = subprocess.Popen(
            [sys.executable, str(HERE / "report.py")],
            env=dict(os.environ, REPORT_PORT=str(port)),
            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
        )
        cls.addClassCleanup(cls.stop_page)
        for _ in range(60):
            if cls.page.poll() is not None:
                break
            try:
                with urlopen(cls.base, timeout=1):
                    return
            except URLError:
                time.sleep(0.05)
        raise RuntimeError("The report did not start; check psql and the disposable PG database settings.")

    @classmethod
    def stop_page(cls):
        cls.page.terminate()
        try:
            cls.page.wait(timeout=3)
        except subprocess.TimeoutExpired:
            cls.page.kill()
            cls.page.wait()

    def page_for(self, week=None):
        url = self.base if week is None else self.base + "?" + urlencode({"week": week})
        with urlopen(url, timeout=6) as response:
            return response.read().decode()

    def test_seeded_report_has_clean_csv_and_matching_page(self):
        result = sql("2026-10-26")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stderr, "")
        dmy = sql("2026-10-26", settings=READ_ONLY + " -c datestyle=SQL,DMY")
        self.assertEqual(dmy.returncode, 0, dmy.stderr)
        self.assertEqual(dmy.stdout, result.stdout)
        self.assertEqual(result.stdout.splitlines()[0],
                         "ordered_on,order_no,currency_code,line_count,net_order_value,"
                         "currency_order_count,currency_week_net")
        rows = list(csv.DictReader(StringIO(result.stdout)))
        expected = next(row for row in rows if row["order_no"] == "SO-2026-0003")
        self.assertEqual((expected["currency_code"], expected["line_count"], expected["net_order_value"]),
                         ("TRY", "1", "9800.00"))
        page = self.page_for("2026-10-26")
        self.assertIn("SO-2026-0003", page)
        self.assertIn("9.800,00", page)

    def test_invalid_dates_are_errors_not_shifted_or_empty_reports(self):
        for invalid in ("2026-10-28", "2026-02-30", "20261026", "2026-W44-1",
                        "1999-12-27", "2100-01-04", "infinity", ""):
            with self.subTest(invalid=invalid):
                result = sql(invalid)
                self.assertNotEqual(result.returncode, 0)
                self.assertEqual(result.stdout, "")
                self.assertIn(MESSAGE, result.stderr)
                with self.assertRaises(HTTPError) as error:
                    self.page_for(invalid)
                with error.exception as response:
                    self.assertEqual(response.code, 400)
                    self.assertIn(MESSAGE, response.read().decode())

    def test_boundary_mondays_are_valid_even_with_no_orders(self):
        for week in ("2000-01-03", "2099-12-28"):
            with self.subTest(week=week):
                result = sql(week)
                self.assertEqual(result.returncode, 0, result.stderr)
                self.assertEqual(list(csv.DictReader(StringIO(result.stdout))), [])
                self.assertIn("Bu haftada onaylı sipariş yok.", self.page_for(week))

    def test_default_is_istanbul_week_independent_of_postgres_settings(self):
        today = datetime.now(ZoneInfo("Europe/Istanbul")).date()
        week = today - timedelta(days=today.weekday())
        next_week = week + timedelta(days=6)
        options = READ_ONLY + " -c timezone=Pacific/Honolulu -c datestyle=SQL,DMY"
        default = sql(settings=options)
        explicit = sql(week.isoformat(), settings=options)
        self.assertEqual(default.returncode, 0, default.stderr)
        self.assertEqual(explicit.returncode, 0, explicit.stderr)
        self.assertEqual(default.stdout, explicit.stdout)
        self.assertIn(f"{week:%d.%m.%Y} – {next_week:%d.%m.%Y}", self.page_for())


if __name__ == "__main__":
    if not os.environ.get("PGDATABASE") or os.environ.get("PGHOST") not in {"127.0.0.1", "::1"}:
        raise SystemExit("Set PGDATABASE and PGHOST to the disposable, seeded local test database.")
    unittest.main(verbosity=2)
