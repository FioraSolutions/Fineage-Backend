-- Economy freeze for antibot admin (#1564 PR2). Blocks trade, private store, and mail via policy.
ALTER TABLE account_verifications
    ADD COLUMN IF NOT EXISTS economy_frozen boolean NOT NULL DEFAULT false;