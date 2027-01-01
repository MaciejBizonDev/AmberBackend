-- Health and mana regeneration, in percent of the maximum per second (1 = 1%). 0 = none.
-- Run this BEFORE merging/deploying the server code that reads these columns.
-- The currently running server ignores them, so it is safe to run early.

BEGIN;

-- Enemies and NPCs: one rate, off by default
ALTER TABLE enemy_templates
  ADD COLUMN hp_regen   real NOT NULL DEFAULT 0 CHECK (hp_regen   >= 0),
  ADD COLUMN mana_regen real NOT NULL DEFAULT 0 CHECK (mana_regen >= 0);

ALTER TABLE zone_npc_spawns
  ADD COLUMN hp_regen   real NOT NULL DEFAULT 0 CHECK (hp_regen   >= 0),
  ADD COLUMN mana_regen real NOT NULL DEFAULT 0 CHECK (mana_regen >= 0);

-- Players: separate rates in and out of combat. Existing and new players get the defaults.
ALTER TABLE players
  ADD COLUMN hp_regen_in_combat       real NOT NULL DEFAULT 1  CHECK (hp_regen_in_combat       >= 0),
  ADD COLUMN hp_regen_out_of_combat   real NOT NULL DEFAULT 5  CHECK (hp_regen_out_of_combat   >= 0),
  ADD COLUMN mana_regen_in_combat     real NOT NULL DEFAULT 5  CHECK (mana_regen_in_combat     >= 0),
  ADD COLUMN mana_regen_out_of_combat real NOT NULL DEFAULT 10 CHECK (mana_regen_out_of_combat >= 0);

COMMIT;
