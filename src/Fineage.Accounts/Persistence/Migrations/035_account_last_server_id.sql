-- Last game server chosen on the login server-select screen (#3037).

ALTER TABLE accounts ADD COLUMN IF NOT EXISTS last_server_id integer NOT NULL DEFAULT 0;