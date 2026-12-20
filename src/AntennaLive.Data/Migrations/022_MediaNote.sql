-- Note animateur par titre (MED-14) : anecdote, info sur l'artiste, prononciation. Texte libre, supprimé avec le média.
CREATE TABLE media_note (
    media_id INTEGER PRIMARY KEY REFERENCES media(id) ON DELETE CASCADE,
    text TEXT NOT NULL
);
