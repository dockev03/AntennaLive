ALTER TABLE rundown ADD COLUMN target_end_at TEXT;
ALTER TABLE rundown_item ADD COLUMN onair_desk_endpoint TEXT;
ALTER TABLE rundown_item ADD COLUMN onair_desk_rundown_id TEXT;
ALTER TABLE rundown_item ADD COLUMN onair_desk_item_id TEXT;

CREATE TABLE onair_desk_play (
    event_id TEXT PRIMARY KEY REFERENCES as_run(event_id),
    endpoint TEXT NOT NULL,
    rundown_id TEXT NOT NULL,
    item_id TEXT NOT NULL,
    rejection INTEGER
);
CREATE INDEX onair_desk_pending ON onair_desk_play(endpoint) WHERE rejection IS NULL;
