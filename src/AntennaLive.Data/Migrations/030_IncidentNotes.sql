-- ANI-11 : main courante horodatée. Table séparée du journal de diffusion : ni compteurs de passages ni pointage.
CREATE TABLE incident_note (
    id INTEGER PRIMARY KEY,
    recorded_utc_ticks INTEGER NOT NULL,
    author TEXT NOT NULL,
    rundown_id INTEGER,
    text TEXT NOT NULL
);
CREATE INDEX incident_note_time ON incident_note(recorded_utc_ticks);
