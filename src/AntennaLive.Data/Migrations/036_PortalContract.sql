ALTER TABLE media_portal ADD COLUMN strict INTEGER NOT NULL DEFAULT 0 CHECK (strict IN (0, 1));
ALTER TABLE rundown_portal RENAME COLUMN block_key TO portal_id;
