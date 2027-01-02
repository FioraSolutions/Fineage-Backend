# QA panel orchestrator (24/7)

Long-lived headless QA bots with a loopback-only control panel. Uses the same `Fineage.QaBots` behaviors, supervisor bridge, and life-review pipeline as `Fineage.QaBots.Runner` — not the Agent Gate (`Fineage.Agent.*`).

Refs #1565.

## Account modes

| Mode | When | Credentials |
|------|------|-------------|
| **production** | `FINEAGE_QA_PANEL_ACCOUNT_MODE=production` (or a secrets file with `bots[]`) | Pre-created **retail** login accounts in the secrets file. No `FINEAGE_LOGIN_LOADTEST_*` on the panel host. Net auth uses `RegisterIfMissing=false`. |
| **loadtest** | Default for local dev when the secrets file has no `bots[]` | Same as CI smoke: `FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX` + `FINEAGE_LOGIN_LOADTEST_PASSWORD` on the **Login** server only; panel reads the password env locally. |

Production targets a Login/Zone stack with `FINEAGE_ENV=production` (load-test registration and zone cheat flags disabled there). The panel process must **not** set `FINEAGE_LOGIN_LOADTEST_*` or `FINEAGE_ZONE_LOADTEST_*`.

### One-time account setup (production)

Register each bot login with the documented HTTP API (not Net `RegisterIfMissing`):

```http
POST https://login.example.invalid/api/auth/register
Content-Type: application/json

{"username":"qa_bot_1","password":"replace-me","email":null}
```

Create one character per account in-game or let the first panel connection use the normal Net **CreateCharacter** flow after login (same as a retail client with an empty roster). Do not enable load-test env on the server.

### Secrets file (mode `0600`)

Default path: `~/.local/state/fineage/qa-panel-secrets.json` (override with `FINEAGE_QA_SECRETS_FILE`).

```json
{
  "apiKey": "optional-openai-compatible-key",
  "bots": [
    { "account": "qa_bot_1", "password": "replace-me", "characterName": "QaBotOne" },
    { "account": "qa_bot_2", "password": "replace-me", "characterName": "QaBotTwo" },
    { "account": "qa_bot_3", "password": "replace-me", "characterName": "QaBotThree" }
  ]
}
```

- Passwords and API keys are **never** returned by the panel API (only masked hints / account names).
- Bot passwords are **not** writable via the UI — edit this file on the host, then restart workers.
- The UI may still set/clear the optional `apiKey` field for the AI supervisor.

Production expects **3–5** bots (`FINEAGE_QA_PANEL_BOT_COUNT`, default bounds `FINEAGE_QA_PANEL_MIN_BOTS=3`, `FINEAGE_QA_PANEL_MAX_BOTS=5`).

## Run locally (loadtest mode)

```bash
export FINEAGE_ENV=development
export FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX=qapanel
export FINEAGE_LOGIN_LOADTEST_PASSWORD='your-dev-password'
export FINEAGE_QA_PANEL_TOKEN='choose-a-long-random-panel-token'

dotnet run --project tools/Fineage.QaBots.Panel -- \
  --bind 127.0.0.1:8787
```

## Run against production (retail accounts)

```bash
export FINEAGE_QA_PANEL_ACCOUNT_MODE=production
export FINEAGE_QA_PANEL_TOKEN='choose-a-long-random-panel-token'
export FINEAGE_QA_PANEL_BOT_COUNT=3
export FINEAGE_QA_SECRETS_FILE="$HOME/.local/state/fineage/qa-panel-secrets.json"
export FINEAGE_QA_PANEL_LOGIN_HOST=login.example.invalid
export FINEAGE_QA_PANEL_LOGIN_PORT=9106
export FINEAGE_QA_PANEL_ZONE_PORT=9777
# TLS required for non-loopback targets (do not set FINEAGE_QA_PANEL_PLAINTEXT_TRANSPORT)

dotnet run --project tools/Fineage.QaBots.Panel -- \
  --bind 127.0.0.1:8787
```

Open `http://127.0.0.1:8787`, paste the panel token. Bots auto-start unless `FINEAGE_QA_PANEL_AUTOSTART=0`.

## Configuration

| Variable | Purpose |
|----------|---------|
| `FINEAGE_QA_PANEL_TOKEN` | Required. Bearer token for UI + **all** `/api/*` routes (constant-time check). |
| `FINEAGE_QA_PANEL_BIND` | Default `127.0.0.1:8787`. Non-loopback bind still requires the panel token. |
| `FINEAGE_QA_PANEL_ACCOUNT_MODE` | `loadtest` or `production` (auto: `production` when secrets file lists `bots`). |
| `FINEAGE_QA_PANEL_CONFIG` | Scenario YAML (default: `panel-autonomous-24x7.yaml`). |
| `FINEAGE_QA_PANEL_BOT_COUNT` | Overrides scenario `botCount`. |
| `FINEAGE_QA_PANEL_LOGIN_HOST` / `_LOGIN_PORT` / `_ZONE_PORT` | Target stack endpoints. |
| `FINEAGE_QA_PANEL_ALLOW_REMOTE_ENDPOINTS` | Required in loadtest mode for non-loopback login hosts; production mode allows remote targets without this flag. |
| `FINEAGE_QA_PANEL_PLAINTEXT_TRANSPORT` | `1` for loopback dev without TLS only. |
| `FINEAGE_QA_PANEL_AUTOSTART` | `0` to disable auto-start of all bots on panel boot. |
| `FINEAGE_QA_SECRETS_FILE` | API key + bot credentials JSON (`0600`). |
| `FINEAGE_QA_PANEL_MIN_BOTS` / `_MAX_BOTS` | Production fleet size bounds (default 3..5). |
| `FINEAGE_QA_LIFE_REVIEW_INTERVAL_SECONDS` | Same as runner (default 1800). |

Default scenario: retail progression (`forbidLoadtestCombat`), no load-test spawn teleports.

## systemd template (generic placeholders)

```ini
[Unit]
Description=Fineage QA panel orchestrator
After=network.target

[Service]
Type=simple
WorkingDirectory=/opt/fineage/backend
Environment=FINEAGE_QA_PANEL_ACCOUNT_MODE=production
Environment=FINEAGE_QA_PANEL_TOKEN=replace-me
Environment=FINEAGE_QA_PANEL_BIND=127.0.0.1:8787
Environment=FINEAGE_QA_PANEL_BOT_COUNT=3
Environment=FINEAGE_QA_SECRETS_FILE=/var/lib/fineage/qa-panel-secrets.json
Environment=FINEAGE_QA_PANEL_LOGIN_HOST=login.example.invalid
Environment=FINEAGE_QA_PANEL_LOGIN_PORT=9106
Environment=FINEAGE_QA_PANEL_ZONE_PORT=9777
ExecStart=/usr/bin/dotnet /opt/fineage/backend/tools/Fineage.QaBots.Panel/bin/Release/net10.0/Fineage.QaBots.Panel.dll
Restart=on-failure
RestartSec=10

[Install]
WantedBy=multi-user.target
```

Use SSH port-forward or a reverse proxy with TLS to reach the panel; do not expose it on a public interface without additional protection.

## LLM Director (goal layer)

Autonomous bots keep PR2 deterministic motors for moment-to-moment play. An optional **LLM Director** only refreshes high-level goals when meaningful **transitions** fire (level-up, death/respawn, stuck/slice stall, bag full, out of shots, completed goal, zone/town change) or every **5 minutes** after session start, with a **15 s** per-bot cooldown and hourly + daily budgets.

- **Disabled / offline / invalid JSON:** bots continue with `QaAutonomousBrainPolicy`; goals must be `HuntGround` or `Merchant` IDs from the current perception snapshot (same starter region).
- **OpenRouter:** `PUT /api/director/settings` with `https://openrouter.ai/api/v1` and `deepseek/deepseek-v4.1-flash-1214`. Prefer `directorApiKey` in the secrets JSON (falls back to `apiKey` when unset).
- **Emergency stop:** `POST /api/orchestrator/emergency-stop` stops all workers; `POST /api/orchestrator/emergency-stop/reset` with `{"confirm":true}` clears the latch so `start-all` works again.
- **Telemetry:** director settings API includes last error, last goal kind, latency, and call timestamp fields.

## Security

- All HTTP routes under `/` and `/api` require `Authorization: Bearer <FINEAGE_QA_PANEL_TOKEN>` (fail closed).
- API keys and bot passwords live only in the secrets file; GET `/api/secrets` returns masked hints and account names only.
- No production hostnames or credentials belong in the repository; configure targets via environment at deploy time.