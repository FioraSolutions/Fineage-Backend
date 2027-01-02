-- character_auto_shots (037) must be readable by zone runtime like other normalized character tables.
DO $fineage_sec12_041_grants$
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
     WHERE c.relname = 'character_auto_shots'
       AND c.relkind = 'r'
       AND n.nspname = ANY (current_schemas(false))
     ORDER BY array_position(current_schemas(false), n.nspname)
     LIMIT 1;

    IF v_schema IS NULL OR v_schema = '' THEN
        RETURN;
    END IF;

    EXECUTE format(
        'GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE %I.character_auto_shots TO fineage_login, fineage_zone',
        v_schema);
END;
$fineage_sec12_041_grants$;