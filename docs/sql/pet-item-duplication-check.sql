-- Read-only: item object_ids present in both a character bag and any pet bag (#1574).
-- Does not modify data. Run against production/staging Postgres when investigating dup reports.
SELECT ci.object_id,
       ci.character_id,
       ci.item_id,
       ci.count AS character_count,
       p.control_object_id AS pet_collar_object_id,
       p.owner_character_id
FROM character_items ci
JOIN pets p ON TRUE
JOIN LATERAL jsonb_array_elements(p.items) AS pet_row ON TRUE
JOIN LATERAL (
    SELECT (pet_row ->> 'objectId')::bigint AS object_id,
           (pet_row ->> 'itemId')::int AS item_id,
           (pet_row ->> 'count')::int AS count
) pet ON pet.object_id = ci.object_id
WHERE ci.object_id > 0
ORDER BY ci.object_id;