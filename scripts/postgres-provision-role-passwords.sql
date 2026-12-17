-- Provision login passwords for fineage_* runtime roles (run as superuser; not part of forward migrations).
-- Requires psql variables: login_password, zone_password, migrate_password
\set ON_ERROR_STOP on
ALTER ROLE fineage_login PASSWORD :'login_password';
ALTER ROLE fineage_zone PASSWORD :'zone_password';
ALTER ROLE fineage_migrate PASSWORD :'migrate_password';