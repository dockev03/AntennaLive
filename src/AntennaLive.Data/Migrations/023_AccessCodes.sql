-- Code à 6 chiffres d'un profil animateur (PER-08, ADR-56) : hash PBKDF2 salé, jamais le code. NULL = pas de code encore,
-- le profil s'ouvre d'un tap (migration d'une base existante, ou profil que l'Admin n'a pas encore protégé).
-- Le code Admin est un réglage (access.admin.v1). Supprimer le profil emporte son code.
ALTER TABLE presenter ADD COLUMN access_code TEXT;
