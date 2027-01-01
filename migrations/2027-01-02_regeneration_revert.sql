-- Reverts 2027-01-02_regeneration.sql.
-- Deploy server code that doesn't read these columns BEFORE running this.

BEGIN;

ALTER TABLE enemy_templates
  DROP COLUMN hp_regen,
  DROP COLUMN mana_regen;

ALTER TABLE zone_npc_spawns
  DROP COLUMN hp_regen,
  DROP COLUMN mana_regen;

ALTER TABLE players
  DROP COLUMN hp_regen_in_combat,
  DROP COLUMN hp_regen_out_of_combat,
  DROP COLUMN mana_regen_in_combat,
  DROP COLUMN mana_regen_out_of_combat;

COMMIT;
