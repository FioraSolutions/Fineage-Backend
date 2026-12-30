-- Player cabinet (PR 1a): distinguish game client remember-me tokens from short-lived web tokens.
ALTER TABLE account_device_tokens
    ADD COLUMN IF NOT EXISTS scope text NOT NULL DEFAULT 'game';

ALTER TABLE account_device_tokens
    DROP CONSTRAINT IF EXISTS account_device_tokens_scope_check;

ALTER TABLE account_device_tokens
    ADD CONSTRAINT account_device_tokens_scope_check
    CHECK (scope IN ('game', 'web'));

CREATE INDEX IF NOT EXISTS account_device_tokens_device_id_idx
    ON account_device_tokens (device_id);