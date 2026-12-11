-- Recipes and the friend / block lists in the normalized domain (#1224, step 2 of the store split).
--
-- These three lived only in the store_snapshot JSON. A character read from SQL replaced the in-memory row with a
-- projection that carried none of them, so the first read after a restart wiped the learned recipe book, the friend
-- list, the block list and block_all; the next snapshot write then dropped them from the backup too. A silent,
-- permanent loss on an ordinary restart.
--
-- Null means "this column was never saved by this database", empty means "the player has no entries". Recipes are
-- Mobius RecipeList ids (character_recipes.recipe_id), ordered is not meaningful there but stored sorted so a compare
-- does not depend on insert order.
CREATE TABLE IF NOT EXISTS character_recipes (
    character_id int NOT NULL REFERENCES characters (id) ON DELETE CASCADE,
    recipe_id int NOT NULL,
    PRIMARY KEY (character_id, recipe_id)
);

CREATE TABLE IF NOT EXISTS character_friends (
    character_id int NOT NULL REFERENCES characters (id) ON DELETE CASCADE,
    friend_id int NOT NULL,
    friend_name text NOT NULL,
    PRIMARY KEY (character_id, friend_id)
);

CREATE TABLE IF NOT EXISTS character_blocked (
    character_id int NOT NULL REFERENCES characters (id) ON DELETE CASCADE,
    blocked_id int NOT NULL,
    blocked_name text NOT NULL,
    PRIMARY KEY (character_id, blocked_id)
);

-- Mobius keeps block_all on the player, not in the block list: a character with block-all and an empty list still
-- refuses every whisper. Absent (null) = the database has never saved it, distinct from false ("list only").
ALTER TABLE characters ADD COLUMN IF NOT EXISTS block_all boolean NULL;

-- One-time backfill of the rows the snapshot still holds.
--
-- The code-side import runs under `store_meta.snapshot_imported`, which migration 026 already set on every database that
-- had any characters. So on an existing database the flag is present and that import will never run again — without this
-- block every recipe book and friend list that lives only in `store_snapshot` today would be dropped at the next write.
-- Deciding here from the snapshot contents is the same one-time exception 026 documents.
--
-- Each insert is guarded by NOT EXISTS / IS NULL so it can only ever fill a gap, never overwrite a row a live store
-- wrote. This runs once; nothing in boot ever reads the snapshot for these tables again.
INSERT INTO character_recipes (character_id, recipe_id)
SELECT (c.ch ->> 'id')::int, r.value::int
FROM store_snapshot s
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(s.payload -> 'accounts', '[]'::jsonb)) AS a(account)
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(a.account -> 'characters', '[]'::jsonb)) AS c(ch)
         CROSS JOIN LATERAL jsonb_array_elements_text(coalesce(c.ch -> 'knownRecipes', '[]'::jsonb)) AS r(value)
WHERE s.id = 1
  AND jsonb_typeof(c.ch -> 'knownRecipes') = 'array'
  AND r.value ~ '^-?[0-9]+$'
  AND EXISTS (SELECT 1 FROM characters ch2 WHERE ch2.id = (c.ch ->> 'id')::int)
ON CONFLICT (character_id, recipe_id) DO NOTHING;

INSERT INTO character_friends (character_id, friend_id, friend_name)
SELECT (c.ch ->> 'id')::int, (f.entry ->> 'objectId')::int, f.entry ->> 'name'
FROM store_snapshot s
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(s.payload -> 'accounts', '[]'::jsonb)) AS a(account)
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(a.account -> 'characters', '[]'::jsonb)) AS c(ch)
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(c.ch -> 'friends', '[]'::jsonb)) AS f(entry)
WHERE s.id = 1
  AND jsonb_typeof(c.ch -> 'friends') = 'array'
  AND jsonb_typeof(f.entry -> 'objectId') = 'number'
  AND jsonb_typeof(f.entry -> 'name') = 'string'
  AND length(f.entry ->> 'name') > 0
  AND EXISTS (SELECT 1 FROM characters ch2 WHERE ch2.id = (c.ch ->> 'id')::int)
ON CONFLICT (character_id, friend_id) DO NOTHING;

INSERT INTO character_blocked (character_id, blocked_id, blocked_name)
SELECT (c.ch ->> 'id')::int, (b.entry ->> 'objectId')::int, b.entry ->> 'name'
FROM store_snapshot s
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(s.payload -> 'accounts', '[]'::jsonb)) AS a(account)
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(a.account -> 'characters', '[]'::jsonb)) AS c(ch)
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(c.ch -> 'blocked', '[]'::jsonb)) AS b(entry)
WHERE s.id = 1
  AND jsonb_typeof(c.ch -> 'blocked') = 'array'
  AND jsonb_typeof(b.entry -> 'objectId') = 'number'
  AND jsonb_typeof(b.entry -> 'name') = 'string'
  AND length(b.entry ->> 'name') > 0
  AND EXISTS (SELECT 1 FROM characters ch2 WHERE ch2.id = (c.ch ->> 'id')::int)
ON CONFLICT (character_id, blocked_id) DO NOTHING;

UPDATE characters ch
SET block_all = (c.ch ->> 'blockAll')::boolean
FROM store_snapshot s
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(s.payload -> 'accounts', '[]'::jsonb)) AS a(account)
         CROSS JOIN LATERAL jsonb_array_elements(coalesce(a.account -> 'characters', '[]'::jsonb)) AS c(ch)
WHERE s.id = 1
  AND ch.id = (c.ch ->> 'id')::int
  AND ch.block_all IS NULL
  AND jsonb_typeof(c.ch -> 'blockAll') = 'boolean';
