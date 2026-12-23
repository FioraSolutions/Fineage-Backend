-- Siegable clan halls: Mobius clanhall siege state (normalized mirror of snapshot siegableClanHalls).
CREATE TABLE IF NOT EXISTS siegable_clan_halls (
    id int PRIMARY KEY,
    owner_clan_id int NOT NULL DEFAULT 0,
    next_siege_unix_ms bigint NOT NULL DEFAULT 0,
    payload jsonb NOT NULL DEFAULT '{}'::jsonb,
    updated_at timestamptz NOT NULL DEFAULT now()
);

-- Backfill clan-world mirrors from store_snapshot when tables were never populated (pre zone-SQL persistence).
DO $fineage_clan_world_backfill$
DECLARE
    v_schema text;
    v_payload jsonb;
BEGIN
    SELECT n.nspname
      INTO v_schema
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
     WHERE c.relname = 'store_snapshot'
       AND c.relkind = 'r'
       AND n.nspname = ANY (current_schemas(false))
     ORDER BY array_position(current_schemas(false), n.nspname)
     LIMIT 1;

    IF v_schema IS NULL OR v_schema = '' THEN
        RETURN;
    END IF;

    EXECUTE format('SELECT payload FROM %I.store_snapshot WHERE id = 1', v_schema) INTO v_payload;
    IF v_payload IS NULL THEN
        RETURN;
    END IF;

  IF (SELECT count(*) FROM castles) = 0
     AND jsonb_typeof(v_payload -> 'castles') = 'array'
     AND jsonb_array_length(v_payload -> 'castles') > 0 THEN
    INSERT INTO castles (id, owner_clan_id, tax_percent, treasury, siege_unix_ms, payload)
    SELECT
        (elem ->> 'id')::int,
        COALESCE((elem ->> 'ownerClanId')::int, 0),
        COALESCE((elem ->> 'taxPercent')::int, 0),
        COALESCE((elem ->> 'treasury')::bigint, 0),
        COALESCE((elem ->> 'siegeUnixMs')::bigint, 0),
        elem
    FROM jsonb_array_elements(v_payload -> 'castles') AS elem
    ON CONFLICT (id) DO NOTHING;
  END IF;

  IF (SELECT count(*) FROM siege_clans) = 0
     AND jsonb_typeof(v_payload -> 'siegeClans') = 'array'
     AND jsonb_array_length(v_payload -> 'siegeClans') > 0 THEN
    INSERT INTO siege_clans (castle_id, clan_id, side)
    SELECT
        (elem ->> 'castleId')::int,
        (elem ->> 'clanId')::int,
        COALESCE((elem ->> 'side')::smallint, 0::smallint)
    FROM jsonb_array_elements(v_payload -> 'siegeClans') AS elem
    ON CONFLICT DO NOTHING;
  END IF;

  IF (SELECT count(*) FROM castle_manor_production) = 0
     AND jsonb_typeof(v_payload -> 'manorProduction') = 'array'
     AND jsonb_array_length(v_payload -> 'manorProduction') > 0 THEN
    INSERT INTO castle_manor_production (castle_id, seed_id, amount, start_amount, price, next_period)
    SELECT
        (elem ->> 'castleId')::int,
        (elem ->> 'seedId')::int,
        COALESCE((elem ->> 'amount')::bigint, 0),
        COALESCE((elem ->> 'startAmount')::bigint, 0),
        COALESCE((elem ->> 'price')::bigint, 0),
        COALESCE((elem ->> 'nextPeriod')::boolean, false)
    FROM jsonb_array_elements(v_payload -> 'manorProduction') AS elem
    ON CONFLICT DO NOTHING;
  END IF;

  IF (SELECT count(*) FROM castle_manor_procure) = 0
     AND jsonb_typeof(v_payload -> 'manorProcure') = 'array'
     AND jsonb_array_length(v_payload -> 'manorProcure') > 0 THEN
    INSERT INTO castle_manor_procure (castle_id, crop_id, amount, start_amount, price, reward_type, next_period)
    SELECT
        (elem ->> 'castleId')::int,
        (elem ->> 'cropId')::int,
        COALESCE((elem ->> 'amount')::bigint, 0),
        COALESCE((elem ->> 'startAmount')::bigint, 0),
        COALESCE((elem ->> 'price')::bigint, 0),
        COALESCE((elem ->> 'rewardType')::smallint, 0::smallint),
        COALESCE((elem ->> 'nextPeriod')::boolean, false)
    FROM jsonb_array_elements(v_payload -> 'manorProcure') AS elem
    ON CONFLICT DO NOTHING;
  END IF;

  IF (SELECT count(*) FROM siegable_clan_halls) = 0
     AND jsonb_typeof(v_payload -> 'siegableClanHalls') = 'array'
     AND jsonb_array_length(v_payload -> 'siegableClanHalls') > 0 THEN
    INSERT INTO siegable_clan_halls (id, owner_clan_id, next_siege_unix_ms, payload)
    SELECT
        (elem ->> 'id')::int,
        COALESCE((elem ->> 'ownerClanId')::int, 0),
        COALESCE((elem ->> 'nextSiegeUnixMs')::bigint, 0),
        elem
    FROM jsonb_array_elements(v_payload -> 'siegableClanHalls') AS elem
    ON CONFLICT (id) DO NOTHING;
  END IF;
END;
$fineage_clan_world_backfill$;

-- Table is created after 030 granted existing tables; grant runtime roles explicitly.
DO $fineage_sec12_034_grants$
DECLARE
    v_schema text;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'fineage_login') THEN
        RETURN;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'fineage_zone') THEN
        RETURN;
    END IF;

    SELECT n.nspname
      INTO v_schema
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
     WHERE c.relname = 'siegable_clan_halls'
       AND c.relkind = 'r'
       AND n.nspname = ANY (current_schemas(false))
     ORDER BY array_position(current_schemas(false), n.nspname)
     LIMIT 1;

    IF v_schema IS NULL OR v_schema = '' THEN
        RETURN;
    END IF;

    EXECUTE format(
        'GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE %I.siegable_clan_halls TO fineage_login, fineage_zone',
        v_schema);
END;
$fineage_sec12_034_grants$;