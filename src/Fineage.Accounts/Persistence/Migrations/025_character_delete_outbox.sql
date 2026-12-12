-- Delete outbox for the auditable economy (#1181) and the idempotency key of its closures.
--
-- A character delete removes rows the ledger still projects value for. The ledger has exactly one writer (the zone),
-- so the delete cannot post the closing move itself. It appends the event here instead, inside the delete
-- transaction, and the zone drains the queue and posts the closure.
--
-- No foreign key to characters on purpose: the row has to outlive the delete it records. A cascade would erase the
-- only evidence that closure is still owed.
CREATE TABLE IF NOT EXISTS character_deleted (
    event_id bigserial PRIMARY KEY,
    character_id int NOT NULL,
    deleted_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS character_deleted_character_idx ON character_deleted (character_id);

-- Which process has the character in a live session (Mobius keeps a character offline while its delete is armed).
-- A delete refuses while this lease is fresh; the zone refreshes it for its sessions and releases it on leave.
ALTER TABLE characters ADD COLUMN IF NOT EXISTS session_owner text NULL;
ALTER TABLE characters ADD COLUMN IF NOT EXISTS session_heartbeat_ms bigint NOT NULL DEFAULT 0;

CREATE INDEX IF NOT EXISTS characters_session_owner_idx ON characters (session_owner) WHERE session_owner IS NOT NULL;
