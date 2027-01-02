-- Telegram phone verification foundation (#1563 PR1). Raw phone numbers are never stored.
ALTER TABLE accounts
    ADD COLUMN IF NOT EXISTS total_playtime_seconds bigint NOT NULL DEFAULT 0;

CREATE TABLE IF NOT EXISTS account_verifications (
    account_id text PRIMARY KEY REFERENCES accounts (name) ON DELETE CASCADE,
    telegram_user_id bigint NULL,
    phone_hash bytea NULL,
    phone_salt bytea NULL,
    verified_at timestamptz NULL,
    reverify_required boolean NOT NULL DEFAULT false,
    CONSTRAINT account_verifications_phone_salt_len
        CHECK (phone_salt IS NULL OR octet_length(phone_salt) = 16)
);

CREATE UNIQUE INDEX IF NOT EXISTS account_verifications_telegram_user_id_uidx
    ON account_verifications (telegram_user_id)
    WHERE telegram_user_id IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS account_verifications_phone_hash_uidx
    ON account_verifications (phone_hash)
    WHERE phone_hash IS NOT NULL;