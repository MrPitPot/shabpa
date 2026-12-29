-- Source-only migration. Run against an explicitly configured D1 database before enabling the v2 client.
CREATE TABLE IF NOT EXISTS progress_v2 (
  uid TEXT PRIMARY KEY NOT NULL,
  rev INTEGER NOT NULL CHECK(rev > 0),
  blob TEXT NOT NULL
);
