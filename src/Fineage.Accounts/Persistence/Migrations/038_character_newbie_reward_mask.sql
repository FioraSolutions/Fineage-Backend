-- aCis Player.getNewbie() one-time reward bits (MissQueen coupons 16/32).
ALTER TABLE characters ADD COLUMN IF NOT EXISTS newbie_reward_mask integer NOT NULL DEFAULT 0;