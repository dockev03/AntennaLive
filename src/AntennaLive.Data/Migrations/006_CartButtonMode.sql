-- 0 one-shot, 1 boucle, 2 toggle, 3 redémarrage (CW-04). Le mode suit la case : changer le son d'une case le conserve.
ALTER TABLE cart_button ADD COLUMN button_mode INTEGER NOT NULL DEFAULT 0 CHECK (button_mode BETWEEN 0 AND 3);
