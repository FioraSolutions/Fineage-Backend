# QA panel orchestrator (24/7)

Long-lived headless QA bots with a loopback-only control panel. Uses the same `Fineage.QaBots` behaviors, supervisor bridge, and life-review pipeline as `Fineage.QaBots.Runner` — not the Agent Gate (`Fineage.Agent.*`).

## Run locally

```bash
export FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX=qapanel
export FINEAGE_LOGIN_LOADTEST_PASSWORD='your-dev-password'
export FINEAGE_QA_PANEL_TOKEN='choose-a-long-random-panel-token'

dotnet run --project tools/Fineage.QaBots.Panel -- \
  --bind 127.0.0.1:8787
```

Open `http://127.0.0.1:8787`, paste the panel token, then start bots from the UI (or set `FINEAGE_QA_PANEL_AUTOSTART=1`).

## Configuration

| Variable | Purpose |
|----------|---------|
| `FINEAGE_QA_PANEL_TOKEN` | Required. Bearer token for UI + API (constant-time check). |
| `FINEAGE_QA_PANEL_BIND` | Default `127.0.0.1:8787`. Non-loopback bind requires the panel token. |
| `FINEAGE_QA_PANEL_CONFIG` | Scenario YAML (default: `panel-autonomous-24x7.yaml`). |
| `FINEAGE_QA_PANEL_BOT_COUNT` | Overrides scenario `botCount`. |
| `FINEAGE_QA_PANEL_LOGIN_HOST` / `_LOGIN_PORT` / `_ZONE_PORT` | Target stack endpoints. |
| `FINEAGE_QA_PANEL_ALLOW_REMOTE_ENDPOINTS` | Set `1` to allow non-loopback login hosts (default refuses, same as CI smoke). |
| `FINEAGE_QA_PANEL_PLAINTEXT_TRANSPORT` | `1` for loopback dev without TLS. |
| `FINEAGE_QA_PANEL_AUTOSTART` | `0` to disable auto-start of all bots on panel boot. |
| `FINEAGE_QA_SECRETS_FILE` | OpenAI-compatible API key JSON (default: `~/.local/state/fineage/qa-panel-secrets.json`, mode `0600`). |
| `FINEAGE_QA_SUPERVISOR` | Ignored by the panel — supervisor mode is controlled from the UI. |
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
Environment=FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX=qapanel
Environment=FINEAGE_LOGIN_LOADTEST_PASSWORD=replace-me
Environment=FINEAGE_QA_PANEL_TOKEN=replace-me
Environment=FINEAGE_QA_PANEL_BIND=127.0.0.1:8787
Environment=FINEAGE_QA_PANEL_LOGIN_HOST=127.0.0.1
Environment=FINEAGE_QA_PANEL_LOGIN_PORT=9106
Environment=FINEAGE_QA_PANEL_ZONE_PORT=9777
ExecStart=/usr/bin/dotnet /opt/fineage/backend/tools/Fineage.QaBots.Panel/bin/Release/net10.0/Fineage.QaBots.Panel.dll
Restart=on-failure
RestartSec=10

[Install]
WantedBy=multi-user.target
```

Use SSH port-forward or a reverse proxy with TLS to reach the panel; do not expose it on a public interface without additional protection.

## Security

- API keys live only in the secrets file; GET `/api/secrets` returns `configured` + masked hint.
- No production hostnames or credentials belong in the repository; configure targets via environment at deploy time.