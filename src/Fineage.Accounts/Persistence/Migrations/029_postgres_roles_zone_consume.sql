-- SEC-12 (#1317): runtime roles, least-privilege grants, and SECURITY DEFINER zone ticket consumption.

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
CREATE OR REPLACE FUNCTION fineage_consume_zone_ticket(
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
SET search_path = public
AS $$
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
    v_now_ms bigint;
    v_expires_unix bigint;
    v_ban jsonb;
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
    FROM zone_tickets z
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
    FROM characters c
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
    FROM world_state ws
   WHERE ws.system = 'punishment';

  IF NOT FOUND THEN
    RAISE EXCEPTION 'punishment state is missing: no world_state row for system=''punishment'' in zone ticket consume';
  END IF;

  SELECT floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint INTO v_now_ms;

  -- Ban checks mirror AccountLoginBanRules (rows: affect=Account, type=Ban).
  IF EXISTS (
      SELECT 1
        FROM jsonb_array_elements(COALESCE(v_payload::jsonb -> 'rows', '[]'::jsonb)) AS row
       WHERE (row ->> 'affect')::int = 0
         AND (row ->> 'type')::int = 0
         AND lower(row ->> 'key') = lower(btrim(p_account))
         AND (
           COALESCE((row ->> 'expirationUnixMs')::bigint, 0) = 0
           OR v_now_ms <= (row ->> 'expirationUnixMs')::bigint)) THEN
    outcome := 'account_banned';
    RETURN NEXT;
    RETURN;
  END IF;

  UPDATE zone_tickets z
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
END $$;

REVOKE ALL ON FUNCTION fineage_consume_zone_ticket(bytea, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION fineage_consume_zone_ticket(bytea, text, text) TO fineage_zone;

REVOKE ALL ON TABLE zone_tickets FROM fineage_zone;

-- Login issues tickets and operates on account credentials; Zone reads only non-secret account columns.
REVOKE ALL ON TABLE accounts FROM PUBLIC;
GRANT ALL ON TABLE accounts TO fineage_login;
GRANT SELECT (name, email, language), UPDATE (language) ON accounts TO fineage_zone;

GRANT SELECT, INSERT, DELETE ON TABLE zone_tickets TO fineage_login;

-- Schema owner: migrations and SECURITY DEFINER function owner.
GRANT fineage_migrate TO CURRENT_USER;
GRANT ALL ON SCHEMA public TO fineage_migrate;
GRANT ALL ON ALL TABLES IN SCHEMA public TO fineage_migrate;
GRANT ALL ON ALL SEQUENCES IN SCHEMA public TO fineage_migrate;
GRANT ALL ON ALL FUNCTIONS IN SCHEMA public TO fineage_migrate;
ALTER FUNCTION fineage_consume_zone_ticket(bytea, text, text) OWNER TO fineage_migrate;

-- Zone runtime: gameplay tables (inherit future tables in public via default privileges below).
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO fineage_zone;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO fineage_zone;
REVOKE ALL ON TABLE accounts FROM fineage_zone;
GRANT SELECT (name, email, language), UPDATE (language) ON accounts TO fineage_zone;

GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO fineage_login;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO fineage_login;

ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT ALL ON TABLES TO fineage_migrate;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT ALL ON SEQUENCES TO fineage_migrate;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO fineage_login;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO fineage_zone;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO fineage_login, fineage_zone;

-- Local bootstrap superuser may still connect during migration to provision role passwords.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'fineage') THEN
        GRANT fineage_migrate TO fineage;
        GRANT fineage_login TO fineage;
        GRANT fineage_zone TO fineage;
    END IF;
END $$;