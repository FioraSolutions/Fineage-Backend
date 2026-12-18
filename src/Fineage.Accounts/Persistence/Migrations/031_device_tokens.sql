-- SEC-14 (#1319): revocable device remember-me tokens. Only HMAC-SHA256(token) is stored.
CREATE TABLE IF NOT EXISTS account_device_tokens (
    account_id text NOT NULL REFERENCES accounts (name) ON DELETE CASCADE,
    device_id text NOT NULL,
    device_name text NULL,
    token_hash bytea NOT NULL,
    previous_token_hash bytea NULL,
    issued_at timestamptz NOT NULL,
    expires_at timestamptz NOT NULL,
    revoked_at timestamptz NULL,
    PRIMARY KEY (account_id, device_id)
);

CREATE INDEX IF NOT EXISTS account_device_tokens_expires_at_idx
    ON account_device_tokens (expires_at);

CREATE INDEX IF NOT EXISTS account_device_tokens_active_account_idx
    ON account_device_tokens (account_id)
    WHERE revoked_at IS NULL;