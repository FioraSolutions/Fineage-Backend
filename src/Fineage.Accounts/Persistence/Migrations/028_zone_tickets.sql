-- SEC-3 (#1308): opaque Login→Zone handoff tickets. Only SHA-256 of the token is stored.
CREATE TABLE IF NOT EXISTS zone_tickets (
    token_hash bytea PRIMARY KEY,
    account_id text NOT NULL,
    character_id integer NOT NULL REFERENCES characters (id),
    zone_id text NOT NULL,
    issued_at timestamptz NOT NULL,
    expires_at timestamptz NOT NULL,
    consumed_at timestamptz NULL
);

CREATE INDEX IF NOT EXISTS zone_tickets_expires_at_idx ON zone_tickets (expires_at);