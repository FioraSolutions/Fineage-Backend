-- SEC-4 (#1309): account-scoped session lease with monotonic fencing generation.

CREATE TABLE IF NOT EXISTS account_session_leases (
    account_id text PRIMARY KEY,
    character_id integer NOT NULL REFERENCES characters (id) ON DELETE CASCADE,
    zone_id text NOT NULL,
    session_id uuid NOT NULL,
    generation bigint NOT NULL,
    heartbeat_ms bigint NOT NULL
);

CREATE INDEX IF NOT EXISTS account_session_leases_zone_id_idx
    ON account_session_leases (zone_id);

ALTER TABLE characters
    ADD COLUMN IF NOT EXISTS session_id uuid NULL,
    ADD COLUMN IF NOT EXISTS session_generation bigint NOT NULL DEFAULT 0;

CREATE INDEX IF NOT EXISTS characters_session_fence_idx
    ON characters (id, session_id, session_generation)
    WHERE session_id IS NOT NULL;