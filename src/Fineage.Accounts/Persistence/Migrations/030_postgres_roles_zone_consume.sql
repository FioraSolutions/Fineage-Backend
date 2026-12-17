-- SEC-12 (#1317): runtime roles, least-privilege grants, and SECURITY DEFINER zone ticket consumption.
-- Punishment payload schema version must match Fineage.Game.Punishment.PunishmentStateJson.SchemaVersion (=1).

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'fineage_migrate') THEN
        CREATE ROLE fineage_migrate LOGIN INHERIT;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'fineage_login') THEN
        CREATE ROLE fineage_login LOGIN INHERIT;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'fineage_zone') THEN
        CREATE ROLE fineage_zone LOGIN INHERIT;
    END IF;
END $$;

-- Opaque ticket consumption for Zone runtime without direct DML on zone_tickets / accounts password columns.
-- Bind DEFINER body to the schema where the function is created (public in production, fineage_test_* in CI).
DO $fineage_sec12$
DECLARE
    v_schema text;
BEGIN
    SELECT n.nspname
      INTO v_schema
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
     WHERE c.relname = 'zone_tickets'
       AND c.relkind = 'r'
       AND n.nspname = ANY (current_schemas(false))
     ORDER BY array_position(current_schemas(false), n.nspname)
     LIMIT 1;

    IF v_schema IS NULL OR v_schema = '' THEN
        RAISE EXCEPTION '030_postgres_roles_zone_consume: zone_tickets not found in search_path %',
            current_setting('search_path');
    END IF;

    EXECUTE format(
        $create$
        CREATE OR REPLACE FUNCTION %1$I.fineage_consume_zone_ticket(
            p_token_hash bytea,
            p_account text,
            p_zone_id text)
        RETURNS TABLE (
            outcome text,
            account_id text,
            character_id integer,
            character_name text,
            class_id integer,
            race integer,
            sex integer,
            expires_unix bigint)
        LANGUAGE plpgsql
        SECURITY DEFINER
        SET search_path = pg_catalog
        AS $body$
        DECLARE
            v_account text;
            v_character_id integer;
            v_zone_id text;
            v_consumed boolean;
            v_live boolean;
            v_name text;
            v_class_id integer;
            v_race integer;
            v_sex integer;
            v_schema_version integer;
            v_payload text;
            v_rows jsonb;
            v_now_ms bigint;
            v_expires_unix bigint;
            v_punishment_schema_version constant integer := 1;
        BEGIN
          IF p_account IS NULL OR btrim(p_account) = '' THEN
    outcome := 'invalid';
    RETURN NEXT;
    RETURN;
  END IF;

  SELECT z.account_id,
         z.character_id,
         z.zone_id,
         z.consumed_at IS NOT NULL,
         z.expires_at > clock_timestamp()
    INTO v_account, v_character_id, v_zone_id, v_consumed, v_live
    FROM %1$I.zone_tickets z
   WHERE z.token_hash = p_token_hash
   FOR UPDATE;

  IF NOT FOUND THEN
    outcome := 'invalid';
    RETURN NEXT;
    RETURN;
  END IF;

  IF v_consumed THEN
    outcome := 'invalid';
    RETURN NEXT;
    RETURN;
  END IF;

  IF lower(v_account) <> lower(btrim(p_account)) OR v_zone_id <> p_zone_id THEN
    outcome := 'invalid';
    RETURN NEXT;
    RETURN;
  END IF;

  IF NOT v_live THEN
    outcome := 'expired';
    RETURN NEXT;
    RETURN;
  END IF;

  SELECT c.name, c.class_id, c.race, c.sex
    INTO v_name, v_class_id, v_race, v_sex
    FROM %1$I.characters c
   WHERE c.id = v_character_id
     AND lower(c.account) = lower(btrim(p_account))
     AND c.delete_at IS NULL;

  IF NOT FOUND THEN
    outcome := 'invalid';
    RETURN NEXT;
    RETURN;
  END IF;

  SELECT ws.schema_version, ws.payload::text
    INTO v_schema_version, v_payload
    FROM %1$I.world_state ws
   WHERE ws.system = 'punishment';

  IF NOT FOUND THEN
    RAISE EXCEPTION 'punishment state is missing: no world_state row for system=''punishment'' in zone ticket consume';
  END IF;

  IF v_schema_version IS DISTINCT FROM v_punishment_schema_version THEN
    RAISE EXCEPTION 'punishment state at database world_state system=''punishment'' in zone ticket consume has schema version %%; this build reads %%',
      v_schema_version, v_punishment_schema_version;
  END IF;

  v_rows := COALESCE(v_payload::jsonb -> 'rows', v_payload::jsonb -> 'Rows');
  IF v_rows IS NULL OR jsonb_typeof(v_rows) <> 'array' THEN
    RAISE EXCEPTION 'punishment state at database world_state system=''punishment'' in zone ticket consume is missing Rows; world_state system=''punishment''';
  END IF;

  SELECT floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint INTO v_now_ms;

  -- Ban checks mirror AccountLoginBanRules (JsonStringEnumConverter + PascalCase property names).
  IF EXISTS (
      SELECT 1
        FROM jsonb_array_elements(v_rows) AS row
       WHERE lower(COALESCE(row ->> 'affect', row ->> 'Affect')) = 'account'
         AND lower(COALESCE(row ->> 'type', row ->> 'Type')) = 'ban'
         AND lower(COALESCE(row ->> 'key', row ->> 'Key')) = lower(btrim(p_account))
         AND (
           COALESCE((COALESCE(row ->> 'expirationUnixMs', row ->> 'ExpirationUnixMs'))::bigint, 0) = 0
           OR v_now_ms <= (COALESCE(row ->> 'expirationUnixMs', row ->> 'ExpirationUnixMs'))::bigint)) THEN
    outcome := 'account_banned';
    RETURN NEXT;
    RETURN;
  END IF;

  UPDATE %1$I.zone_tickets z
     SET consumed_at = clock_timestamp()
   WHERE z.token_hash = p_token_hash
     AND lower(z.account_id) = lower(btrim(p_account))
     AND z.zone_id = p_zone_id
     AND z.consumed_at IS NULL
     AND z.expires_at > clock_timestamp()
  RETURNING floor(extract(epoch FROM z.expires_at))::bigint INTO v_expires_unix;

  IF v_expires_unix IS NULL THEN
    outcome := 'invalid';
    RETURN NEXT;
    RETURN;
  END IF;

  outcome := 'ok';
  account_id := lower(btrim(p_account));
  character_id := v_character_id;
  character_name := v_name;
  class_id := v_class_id;
  race := v_race;
  sex := v_sex;
          expires_unix := v_expires_unix;
          RETURN NEXT;
        END;
        $body$;
        $create$,
        v_schema);

    -- Schema owner: migrations and SECURITY DEFINER function owner.
    GRANT fineage_migrate TO CURRENT_USER;
    EXECUTE format('GRANT ALL ON SCHEMA %I TO fineage_migrate', v_schema);
    EXECUTE format('GRANT USAGE ON SCHEMA %I TO fineage_login, fineage_zone', v_schema);
    EXECUTE format('GRANT ALL ON ALL TABLES IN SCHEMA %I TO fineage_migrate', v_schema);
    EXECUTE format('GRANT ALL ON ALL SEQUENCES IN SCHEMA %I TO fineage_migrate', v_schema);
    EXECUTE format('GRANT ALL ON ALL FUNCTIONS IN SCHEMA %I TO fineage_migrate', v_schema);

    EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA %I TO fineage_login', v_schema);
    EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA %I TO fineage_zone', v_schema);
    EXECUTE format('GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA %I TO fineage_login, fineage_zone', v_schema);

    -- Narrow zone privileges after broad table grants (bulk GRANT must not restore zone_tickets / full accounts).
    EXECUTE format('REVOKE ALL ON TABLE %I.zone_tickets FROM PUBLIC, fineage_zone', v_schema);
    EXECUTE format('REVOKE ALL ON TABLE %I.accounts FROM PUBLIC, fineage_zone', v_schema);
    EXECUTE format('GRANT SELECT (name, email, language), UPDATE (language) ON TABLE %I.accounts TO fineage_zone', v_schema);
    EXECUTE format('GRANT SELECT, INSERT, DELETE ON TABLE %I.zone_tickets TO fineage_login', v_schema);
    EXECUTE format('GRANT ALL ON TABLE %I.accounts TO fineage_login', v_schema);

    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE fineage_migrate IN SCHEMA %I GRANT ALL ON TABLES TO fineage_migrate', v_schema);
    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE fineage_migrate IN SCHEMA %I GRANT ALL ON SEQUENCES TO fineage_migrate', v_schema);
    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE fineage_migrate IN SCHEMA %I GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO fineage_login', v_schema);
    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE fineage_migrate IN SCHEMA %I GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO fineage_zone', v_schema);
    EXECUTE format('ALTER DEFAULT PRIVILEGES FOR ROLE fineage_migrate IN SCHEMA %I GRANT USAGE, SELECT ON SEQUENCES TO fineage_login, fineage_zone', v_schema);

    EXECUTE format(
        'ALTER FUNCTION %I.fineage_consume_zone_ticket(bytea, text, text) OWNER TO fineage_migrate',
        v_schema);
    EXECUTE format(
        'REVOKE ALL ON FUNCTION %I.fineage_consume_zone_ticket(bytea, text, text) FROM PUBLIC',
        v_schema);
    EXECUTE format(
        'GRANT EXECUTE ON FUNCTION %I.fineage_consume_zone_ticket(bytea, text, text) TO fineage_zone',
        v_schema);
END;
$fineage_sec12$;

-- Local bootstrap superuser may still connect during migration to provision role passwords.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'fineage') THEN
        GRANT fineage_migrate TO fineage;
        GRANT fineage_login TO fineage;
        GRANT fineage_zone TO fineage;
    END IF;
END $$;