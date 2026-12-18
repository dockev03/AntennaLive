ALTER TABLE media ADD COLUMN peak_dbfs REAL;
ALTER TABLE media ADD COLUMN intro_loop INTEGER NOT NULL DEFAULT 0;

-- Nouvelle analyse en tâche de fond : la crête n'était pas enregistrée.
UPDATE media SET revision = revision + 1;
