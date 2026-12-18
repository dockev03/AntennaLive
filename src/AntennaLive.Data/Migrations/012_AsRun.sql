CREATE TABLE as_run (
    event_id TEXT PRIMARY KEY NOT NULL,
    started_utc_ticks INTEGER NOT NULL,
    source TEXT NOT NULL,
    media_id INTEGER,
    rundown_id INTEGER,
    rundown_item_id TEXT,
    title TEXT NOT NULL,
    artist TEXT
);
CREATE INDEX as_run_time ON as_run(started_utc_ticks);
CREATE INDEX as_run_media_time ON as_run(media_id, started_utc_ticks);
