-- SEC-12: grant sequence UPDATE to runtime roles (setval on item_object_id_seq / allocation sync).
-- Migration 030 granted USAGE, SELECT only; ReserveItemObjectIds and WriteAllocationCounters call setval.

DO $fineage_sec12_seq$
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
     WHERE c.relname = 'store_meta'
       AND c.relkind = 'r'
       AND n.nspname = ANY (current_schemas(false))
     ORDER BY array_position(current_schemas(false), n.nspname)
     LIMIT 1;

    IF v_schema IS NULL OR v_schema = '' THEN
        RETURN;
    END IF;

    EXECUTE format(
        'GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA %I TO fineage_login, fineage_zone',
        v_schema);

    EXECUTE format(
        'ALTER DEFAULT PRIVILEGES FOR ROLE fineage_migrate IN SCHEMA %I '
        || 'GRANT USAGE, SELECT, UPDATE ON SEQUENCES TO fineage_login, fineage_zone',
        v_schema);
END;
$fineage_sec12_seq$;