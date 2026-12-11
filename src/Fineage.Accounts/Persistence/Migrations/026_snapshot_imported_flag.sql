-- Boot decides "import the legacy store_snapshot or trust SQL" from this flag alone.
--
-- It used to decide from `SELECT EXISTS (SELECT 1 FROM characters)`. An empty characters table is a valid state —
-- an account whose last character was deleted leaves it empty — so that test read "not initialized" and re-imported
-- the stale store_snapshot, resurrecting the deleted character on the next start. A silent fallback with a data loss
-- consequence.
--
-- This migration gives every database an explicit record instead. Deciding here from row counts is acceptable only
-- because this runs once; boot itself never looks at counts again.
--
-- The signal must survive deleting every character, or the case the fix exists for stays broken: an account whose
-- characters are all deleted has an empty `characters` table. `accounts` rows outlive a character delete (the account
-- is not removed), and so do `character_deleted` outbox rows, so either one proves the SQL side is already the source
-- of truth. Those tables are only ever populated by the snapshot import or by a live store write, both of which happen
-- after the import, so a database still holding its characters only in `store_snapshot` has neither and stays unmarked:
-- its next boot imports once, and the import writes the flag in the same transaction as the rows.
INSERT INTO store_meta (key, value_bigint)
SELECT 'snapshot_imported', 1
WHERE EXISTS (SELECT 1 FROM accounts)
   OR EXISTS (SELECT 1 FROM character_items)
   OR EXISTS (SELECT 1 FROM character_skills)
   OR EXISTS (SELECT 1 FROM character_deleted)
   OR EXISTS (SELECT 1 FROM characters)
ON CONFLICT (key) DO NOTHING;
