-- CON-21 : modèles d'émission (horloges), partagés par tous les animateurs du poste.
CREATE TABLE clock_template (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL COLLATE NOCASE UNIQUE,
    target_ticks INTEGER NOT NULL CHECK (target_ticks > 0)
);
CREATE TABLE clock_slot (
    template_id INTEGER NOT NULL REFERENCES clock_template(id) ON DELETE CASCADE,
    position INTEGER NOT NULL CHECK (position >= 0),
    kind INTEGER NOT NULL CHECK (kind >= 0),
    label TEXT NOT NULL,
    duration_ticks INTEGER NOT NULL CHECK (duration_ticks >= 0),
    category_id INTEGER REFERENCES category(id) ON DELETE SET NULL,
    PRIMARY KEY (template_id, position)
);
