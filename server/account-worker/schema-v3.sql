-- Isolated staging D1 only, additive. Never apply to production without review.
CREATE TABLE IF NOT EXISTS login_v3 (
  code_hash TEXT PRIMARY KEY NOT NULL, poll_hash TEXT NOT NULL,
  expires INTEGER NOT NULL, uid TEXT, consumed INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS session_v3 (
  token_hash TEXT PRIMARY KEY NOT NULL, uid TEXT NOT NULL, expires INTEGER NOT NULL,
  consent TEXT NOT NULL DEFAULT '{}'
);
CREATE INDEX IF NOT EXISTS session_v3_uid ON session_v3(uid);
CREATE TABLE IF NOT EXISTS login_rate_v3 (
  bucket TEXT PRIMARY KEY NOT NULL, count INTEGER NOT NULL, expires INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS portable_profile_v3 (
  uid TEXT PRIMARY KEY NOT NULL, rev INTEGER NOT NULL CHECK(rev > 0),
  blob TEXT NOT NULL, prev_blob TEXT, last_op TEXT NOT NULL, last_hash TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS login_v3_expiry ON login_v3(expires);
CREATE INDEX IF NOT EXISTS session_v3_expiry ON session_v3(expires);
CREATE INDEX IF NOT EXISTS login_rate_v3_expiry ON login_rate_v3(expires);
-- Ephemeral guard within an atomic delete batch; removed before commit.
CREATE TABLE IF NOT EXISTS portable_delete_v3 (
  op TEXT PRIMARY KEY NOT NULL, uid TEXT NOT NULL
);
-- Preferences only, not entitlement or credit. Every read/write revalidates authoritative relay ownership.
CREATE TABLE IF NOT EXISTS portable_look_v3 (
 uid TEXT PRIMARY KEY NOT NULL, wallet_id TEXT NOT NULL, rev INTEGER NOT NULL CHECK(rev>0),
 blob TEXT NOT NULL, last_op TEXT NOT NULL, last_hash TEXT NOT NULL
);
