-- Reverts 2027-01-02_ability_steps.sql.
-- Deploy server code that doesn't read these BEFORE running this.
-- Abilities the migration added to "abilities" stay, older servers don't mind them.

BEGIN;

DROP TABLE ability_steps;

ALTER TABLE abilities
  DROP COLUMN conditions;

COMMIT;
