CREATE TABLE cart_page (
    id INTEGER PRIMARY KEY,
    position INTEGER NOT NULL,
    name TEXT NOT NULL CHECK (length(trim(name)) > 0),
    grid_columns INTEGER NOT NULL DEFAULT 6 CHECK (grid_columns BETWEEN 1 AND 8),
    grid_rows INTEGER NOT NULL DEFAULT 4 CHECK (grid_rows BETWEEN 1 AND 8)
);

-- Les affectations hors de la grille courante sont conservées : réduire puis agrandir la grille ne perd rien.
CREATE TABLE cart_button (
    page_id INTEGER NOT NULL REFERENCES cart_page(id) ON DELETE CASCADE,
    grid_row INTEGER NOT NULL CHECK (grid_row >= 0),
    grid_column INTEGER NOT NULL CHECK (grid_column >= 0),
    media_id INTEGER REFERENCES media(id) ON DELETE SET NULL,
    PRIMARY KEY (page_id, grid_row, grid_column)
);

INSERT INTO cart_page(position, name) VALUES (0, 'Jingles');
