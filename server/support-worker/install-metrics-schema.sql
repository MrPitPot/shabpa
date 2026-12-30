-- Separate D1 database; no ticket, user, Telegram, hardware, IP or contact fields.
CREATE TABLE IF NOT EXISTS install_metrics(
 token_hash TEXT NOT NULL PRIMARY KEY CHECK(length(token_hash)=64),
 version TEXT,
 last_seen_day TEXT,
 revoked_day TEXT,
 CHECK ((revoked_day IS NULL AND version IS NOT NULL AND last_seen_day IS NOT NULL)
     OR (revoked_day IS NOT NULL AND version IS NULL AND last_seen_day IS NULL))
);
