# Shabpa optional progress account (not enabled in bundled app)

Telegram remote-control pairing is not cloud backup. This separate account service
authenticates a Telegram user and saves only level XP, known non-personal medal dates,
best streak, tour completion, and recognized claim markers. It does **not** back up or
authorize spendable feathers, purchases, wardrobe, names, birthday, game time, file
paths, network usage, or settings. Local protected backups remain necessary.
Existing client-submitted v1 snapshots are not authoritative evidence of funds.

## Deployment prerequisites (not performed by this change)

1. Provision/configure the existing ACCOUNTS KV namespace and a D1 database bound as
   PROGRESS. Apply `schema.sql` using the approved deployment process.
2. Use the already authorized Telegram bot integration and existing private
   TELEGRAM_BOT_TOKEN, WEBHOOK_SECRET and PEPPER configuration. Never rotate PEPPER
   casually, since this changes every opaque account identity. If the bot has an
   active relay, integrate routing with that relay; do not replace its webhook.
3. Deploy to the approved TLS origin. Confirm account isolation, authentication,
   revocation and backup restore against a controlled test account.
4. Only then set `AccountService.DefaultServer` to that exact verified HTTPS origin.
   The application explicitly reports backup unavailable until configured.

## API
/v1 login/start, login/poll, logout and account deletion retain their authenticated
contract. /v2/progress uses schema=2, the authenticated account ID, D1 revision, and
strictly allowlisted progress. GET must succeed before PUT. D1 conditional updates
atomically detect conflicts; the client retries with monotonic metadata merge.
Legacy /v1/save reads stay available to authenticated old clients; writes return 426
to avoid old versions corrupting historical snapshots. Legacy data stays separate
and is projected into recognized metadata on first v2 restore.

The response explicitly says walletStatus=unavailable. A separate authenticated,
transactional server ledger is required for authoritative feathers and purchases;
they must not be reconstructed from arbitrary client claims. A successful progress
sync is not proof that such a ledger exists. No production server configuration
or secret is included here.

Run the fake-server regression checks with `node test.mjs`.
