-- Separate patrol, chase and flee speeds (tiles per second) for enemies and NPCs.
-- NULL = use the row's "speed". 0 = doesn't move in that mode.
-- Run this BEFORE deploying the server code that reads these columns.
-- zone_npc_spawns: only patrol_speed has an effect today, NPCs don't chase or flee.

BEGIN;

ALTER TABLE enemy_templates
  ADD COLUMN patrol_speed real NULL CHECK (patrol_speed >= 0),
  ADD COLUMN chase_speed  real NULL CHECK (chase_speed  >= 0),
  ADD COLUMN flee_speed   real NULL CHECK (flee_speed   >= 0);

ALTER TABLE zone_npc_spawns
  ADD COLUMN patrol_speed real NULL CHECK (patrol_speed >= 0),
  ADD COLUMN chase_speed  real NULL CHECK (chase_speed  >= 0),
  ADD COLUMN flee_speed   real NULL CHECK (flee_speed   >= 0);

-- Start every mode at the existing movement speed
UPDATE enemy_templates SET patrol_speed = speed, chase_speed = speed, flee_speed = speed;
UPDATE zone_npc_spawns SET patrol_speed = speed, chase_speed = speed, flee_speed = speed;

COMMIT;
