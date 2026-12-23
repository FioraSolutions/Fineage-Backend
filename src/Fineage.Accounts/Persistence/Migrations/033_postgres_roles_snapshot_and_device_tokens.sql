-- SEC-12 follow-up (#1429 review): store_snapshot least-privilege, sequence grants, device tokens.

DO $fineage_sec12_033$
DECLARE
    v_schema text;
    v_seq record;
    v_has_update boolean;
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
     WHERE c.relname = 'store_meta'
       AND c.relkind = 'r'
       AND n.nspname = ANY (current_schemas(false))
     ORDER BY array_position(current_schemas(false), n.nspname)
     LIMIT 1;

    IF v_schema IS NULL OR v_schema = '' THEN
        RETURN;
    END IF;

    -- Ensure runtime roles can call setval (032 could WARN-skip when objects were owned by superuser).
    FOR v_seq IN
        SELECT c.oid::regclass AS seq_name
          FROM pg_catalog.pg_class c
          JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
         WHERE n.nspname = v_schema
           AND c.relkind = 'S'
    LOOP
        -- Identity-column sequences stay owned by their table; GRANT is enough for runtime setval.
        BEGIN
            EXECUTE format('ALTER SEQUENCE %s OWNER TO fineage_migrate', v_seq.seq_name);
        EXCEPTION
            WHEN sqlstate '0A000' THEN
                NULL;
        END;
        EXECUTE format(
            'GRANT USAGE, SELECT, UPDATE ON SEQUENCE %s TO fineage_login, fineage_zone',
            v_seq.seq_name);
    END LOOP;

    EXECUTE format(
        'ALTER DEFAULT PRIVILEGES FOR ROLE fineage_migrate IN SCHEMA %I '
        || 'GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO fineage_login, fineage_zone',
        v_schema);

    -- item_object_id_seq is the hot path for ReserveItemObjectIds; assert UPDATE is present.
    SELECT has_sequence_privilege('fineage_zone', format('%I.item_object_id_seq', v_schema), 'UPDATE')
      INTO v_has_update;
    IF NOT COALESCE(v_has_update, false) THEN
        RAISE EXCEPTION '033: fineage_zone lacks UPDATE on %.item_object_id_seq', v_schema;
    END IF;

    SELECT has_sequence_privilege('fineage_login', format('%I.item_object_id_seq', v_schema), 'UPDATE')
      INTO v_has_update;
    IF NOT COALESCE(v_has_update, false) THEN
        RAISE EXCEPTION '033: fineage_login lacks UPDATE on %.item_object_id_seq', v_schema;
    END IF;

    -- account_device_tokens (031): Login only.
    EXECUTE format('REVOKE ALL ON TABLE %I.account_device_tokens FROM PUBLIC, fineage_zone', v_schema);
    EXECUTE format(
        'GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE %I.account_device_tokens TO fineage_login',
        v_schema);

    -- Zone must not read or write backup JSON (credentials + clobbering); Login retains full access.
    EXECUTE format('REVOKE ALL ON TABLE %I.store_snapshot FROM PUBLIC, fineage_zone', v_schema);
    EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE %I.store_snapshot TO fineage_login', v_schema);
END;
$fineage_sec12_033$;