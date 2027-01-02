-- Abilities become chains of steps with parameters, plus a list of conditions.
-- Run this BEFORE merging/deploying the server code that reads it.
-- The currently running server ignores all of it, so it is safe to run early.
--
-- After the deploy the server also uses cooldown, mana_cost and range from "abilities"
-- (until now those were hardcoded and the table was only shown to players). Check them first:
--   SELECT ability_id, cooldown, mana_cost, range FROM abilities;
-- Hardcoded until now: basic_attack 1 / 0 / 1, power_strike 5 / 0 / 1, fireball 3 / 3 / 5

BEGIN;

-- All conditions must hold, e.g. [{"type": "target_hp_below", "value": 20}]
ALTER TABLE abilities
  ADD COLUMN conditions jsonb NOT NULL DEFAULT '[]' CHECK (jsonb_typeof(conditions) = 'array');

-- Abilities the server uses that may be missing from the table
INSERT INTO abilities (ability_id, name, description, icon_path, cooldown, mana_cost, range, is_auto_attack)
SELECT v.* FROM (VALUES
  ('basic_attack', 'Basic Attack', '', '', 1, 0, 1, true),
  ('power_strike', 'Power Strike', '', '', 5, 0, 1, false),
  ('fireball',     'Fireball',     '', '', 3, 3, 5, false)
) AS v(ability_id, name, description, icon_path, cooldown, mana_cost, range, is_auto_attack)
WHERE NOT EXISTS (SELECT 1 FROM abilities a WHERE a.ability_id = v.ability_id);

CREATE TABLE ability_steps (
  ability_id text  NOT NULL REFERENCES abilities(ability_id) ON DELETE CASCADE,
  step_order int   NOT NULL,
  step_type  text  NOT NULL,
  params     jsonb NOT NULL DEFAULT '{}' CHECK (jsonb_typeof(params) = 'object'),
  PRIMARY KEY (ability_id, step_order)
);

INSERT INTO ability_steps (ability_id, step_order, step_type, params) VALUES
  ('basic_attack', 1, 'select_target', '{"targets": "enemies", "line_of_sight": true}'),
  ('basic_attack', 2, 'damage',        '{"amount": 10, "attack_power_scaling": 0.5, "targets": "enemies"}'),

  ('power_strike', 1, 'select_target', '{"targets": "enemies", "line_of_sight": true}'),
  ('power_strike', 2, 'damage',        '{"amount": 10, "attack_power_scaling": 0.5, "targets": "enemies"}'),

  ('fireball',     1, 'select_target', '{"targets": "enemies", "line_of_sight": true}'),
  ('fireball',     2, 'cast_time',     '{"seconds": 0.5}'),
  ('fireball',     3, 'projectile',    '{"speed": 10, "prefab": "fireball"}'),
  ('fireball',     4, 'damage',        '{"amount": 50, "attack_power_scaling": 1.0, "targets": "enemies"}'),
  ('fireball',     5, 'splash',        '{"radius": 1, "amount": 25, "attack_power_scaling": 0.5, "targets": "enemies"}');

COMMIT;
