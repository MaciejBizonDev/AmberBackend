-- Reverts 2027-01-01_movement_speeds.sql.
-- Deploy server code that doesn't read these columns BEFORE running this.

BEGIN;

ALTER TABLE enemy_templates
  DROP COLUMN patrol_speed,
  DROP COLUMN chase_speed,
  DROP COLUMN flee_speed;

ALTER TABLE zone_npc_spawns
  DROP COLUMN patrol_speed,
  DROP COLUMN chase_speed,
  DROP COLUMN flee_speed;

COMMIT;
