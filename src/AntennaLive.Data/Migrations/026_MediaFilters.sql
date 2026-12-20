-- MED-25 : recherches enregistrées de la médiathèque, partagées par tous les animateurs du poste.
CREATE TABLE media_filter (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL COLLATE NOCASE UNIQUE,
    criteria TEXT NOT NULL
);
