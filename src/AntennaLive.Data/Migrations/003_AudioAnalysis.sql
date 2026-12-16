ALTER TABLE media ADD COLUMN revision INTEGER NOT NULL DEFAULT 1;
ALTER TABLE media ADD COLUMN analyzed_revision INTEGER NOT NULL DEFAULT 0;
ALTER TABLE media ADD COLUMN analysis_failed INTEGER NOT NULL DEFAULT 0;
ALTER TABLE media ADD COLUMN loudness_lufs REAL;
ALTER TABLE media ADD COLUMN analyzed_duration_ticks INTEGER;
ALTER TABLE media ADD COLUMN leading_silence_ticks INTEGER;
ALTER TABLE media ADD COLUMN trailing_silence_ticks INTEGER;
ALTER TABLE media ADD COLUMN waveform BLOB;

CREATE INDEX media_pending_analysis ON media(id) WHERE revision <> analyzed_revision;
