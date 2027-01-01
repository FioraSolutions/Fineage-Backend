-- Mobius auto soul/spirit shot item ids enabled per character (RequestAutoSoulShot).
CREATE TABLE IF NOT EXISTS character_auto_shots (
    character_id int NOT NULL REFERENCES characters (id) ON DELETE CASCADE,
    item_id int NOT NULL CHECK (item_id > 0),
    PRIMARY KEY (character_id, item_id)
);
-- No backfill here: PostgresAccountStore.Open re-projects normalized rows from store_snapshot.