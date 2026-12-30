# Optional installation statistics (staging first)

Default: no consent, no token/file or outbound metrics. Settings > Optional
installation statistics is unchecked. With explicit consent the app generates
a random 256-bit token stored separately (DPAPI CurrentUser on Windows, not
in the state JSON, checkpoint/backup allowlist or cloud profile). The app
posts only that token and version to the fixed HTTPS project support endpoint
at most once per UTC day. No cookie, account ID, names, contacts, hardware,
game data, fingerprint or client-supplied timestamps. The worker does not
store or log IPs in the metrics database; IPs necessarily transit Cloudflare's
network infrastructure. Keep worker request/body logging disabled.

The separate D1 table stores only a token digest, latest version and UTC day.
The admin summary returns two aggregate counts, not IDs: participating
installations seen within 90 days and active within 30. These are approximate
opt-in counts, not all installations or unique people (a reinstall that erases
the local file creates a new token; a shared PC/profile is one installation).
Public reporting endpoints cannot prove actual app installation without a
device fingerprint; do not present the count as abuse-proof. Apply an
appropriate free-plan edge rate limit before activation; avoid fake records
and never use the metric to gate app functionality.

Opt-out is local immediately; an off marker protects against a crash between
revocation and replacing consent. A deletion request is persisted and retried
at most daily when offline. Server deletes activity/version and keeps only a
non-counting digest tombstone for at most 30 days to block delayed reports.
Inactive records expire after 90 days. Re-opt-in is available after deletion
is acknowledged and generates a fresh token. No real user data in test.

## Local verification
- `node test.mjs` (legacy support regression).
- `node install-metrics-test.mjs` (real SQLite SQL, consent/revoke/auth/expiry).
- From repo root `dotnet run --project tools/InstallMetricsFixture -- server/support-worker/metrics-fixture/serve.mjs`
  (real C# client/request JSON -> HTTP loopback -> actual Worker & SQLite;
  synthetic tokens only; local fixture closes itself, no deployment).
- DiagnosticCore tests and WPF test project compile; native app private QA
  without flag cannot send data. Verify UI wording/default off and owner UI.

## Real staging (no production deployment)
Use a separate staging Worker and separate empty D1 database on an authorized
Cloudflare Free account, with request logging disabled and a staging-only
secret. Check current plan/remaining limits before creating resources. Copy
the example staging config locally and replace its UUID with the actual
staging D1 ID. Run the schema migration on that database only and deploy
the staging worker (never the live support worker, ticket KV or account bot).
Expected fixed staging URL:
`https://shabpa-support-metrics-staging.amber-garden-174c.workers.dev`.
Only PrivateQaBuild + `--dry-run --install-metrics-staging`, isolated synthetic
qa-profile and explicit user consent may contact it. No normal client can
select the staging URL. Start with empty database and use synthetic accounts,
then revoke each fixture and verify zero active rows. Check aggregate owner
gate, false admin key refusal, offline opt-out, retry/restart, actual D1 SQL,
expiry and free quota. Do not put the staging secret/token in chat/logs.

For production: reconcile active support worker source (do not overwrite a
newer deployment), bind a separate empty D1 database named
INSTALL_METRICS and enable via explicit vars only after staging succeeds and
user approves change, and confirm existing ticket paths/owner auth unaffected.
Use production owner-authenticated `GET /admin/install-metrics` in the existing
owner panel; it only sends its existing bound credential to the same built-in
support endpoint. Do not send it to custom support endpoints. Enable the
daily expiry cron, verify free quota, and validate actual Windows opt-in UX.
Neither release, real user collection nor paid plan change is approved merely
by creating this private patch.
