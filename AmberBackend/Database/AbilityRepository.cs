using AmberBackend.Combat;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AmberBackend.Database
{
    /// <summary>
    /// Loads ability definitions and player ability assignments from the DB.
    /// </summary>
    public class AbilityRepository
    {
        private readonly string _connectionString;

        public AbilityRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        // Unknown or missing parameters are errors, so a typo in the database doesn't go unnoticed
        private static readonly JsonSerializerSettings ParamSettings = new JsonSerializerSettings
        {
            MissingMemberHandling = MissingMemberHandling.Error,
            ContractResolver = new DefaultContractResolver { NamingStrategy = new SnakeCaseNamingStrategy() },
            Converters = { new StringEnumConverter(new SnakeCaseNamingStrategy(), allowIntegerValues: false) }
        };

        /// <summary>
        /// Load every ability with its conditions and steps. Invalid abilities are logged and left out.
        /// </summary>
        public Dictionary<string, AbilityDefinition> LoadDefinitions()
        {
            var rows = new List<(AbilityDefinition ability, string conditions)>();
            var steps = new List<(string abilityId, string type, string parameters)>();

            using var conn = new NpgsqlConnection(_connectionString);
            conn.Open();

            using (var cmd = new NpgsqlCommand("SELECT ability_id, cooldown, mana_cost, range, conditions::text FROM abilities", conn))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    rows.Add((new AbilityDefinition
                    {
                        AbilityId = reader.GetString(0),
                        Cooldown = reader.GetFloat(1),
                        ManaCost = reader.GetInt32(2),
                        Range = reader.GetInt32(3)
                    }, reader.GetString(4)));
                }
            }

            using (var cmd = new NpgsqlCommand("SELECT ability_id, step_type, params::text FROM ability_steps ORDER BY ability_id, step_order", conn))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                    steps.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }

            var abilities = new Dictionary<string, AbilityDefinition>();
            foreach (var (ability, conditions) in rows)
            {
                try
                {
                    ability.Conditions = ParseConditions(conditions);
                    ability.Steps = steps.Where(s => s.abilityId == ability.AbilityId)
                        .Select(s => ParseStep(s.type, s.parameters)).ToList();

                    if (ability.Steps.FirstOrDefault() is not SelectTargetStep)
                        throw new JsonException("the first step must be select_target");

                    abilities[ability.AbilityId] = ability;
                }
                catch (JsonException ex)
                {
                    Console.WriteLine($"[AbilityRepository] ERROR: ability '{ability.AbilityId}' can't be used: {ex.Message}");
                }
            }

            Console.WriteLine($"[AbilityRepository] Loaded {abilities.Count} of {rows.Count} ability definitions");
            return abilities;
        }

        private static List<AbilityCondition> ParseConditions(string json)
        {
            var conditions = JsonConvert.DeserializeObject<List<AbilityCondition>>(json, ParamSettings);
            var unknown = conditions.FirstOrDefault(c => !AbilityCondition.IsKnown(c.Type));
            return unknown == null ? conditions : throw new JsonException($"unknown condition '{unknown.Type}'");
        }

        private static AbilityStep ParseStep(string type, string parameters)
        {
            if (!AbilityStep.Types.TryGetValue(type, out var stepType))
                throw new JsonException($"unknown step '{type}'");

            var step = (AbilityStep)JsonConvert.DeserializeObject(parameters, stepType, ParamSettings);
            if (step is ProjectileStep { Speed: <= 0 })
                throw new JsonException("projectile speed must be above 0");
            return step;
        }

        /// <summary>
        /// Load the abilities a specific player has, joined with ability definitions.
        /// </summary>
        public List<AbilityData> LoadPlayerAbilities(string playerId)
        {
            var abilities = new List<AbilityData>();

            using var conn = new NpgsqlConnection(_connectionString);
            conn.Open();

            using var cmd = new NpgsqlCommand(@"
                SELECT a.ability_id, a.name, a.description, a.icon_path,
                       a.cooldown, a.mana_cost, a.range, a.is_auto_attack,
                       pa.slot_index
                FROM player_abilities pa
                JOIN abilities a ON a.ability_id = pa.ability_id
                WHERE pa.player_id = @playerId
                ORDER BY pa.slot_index NULLS LAST", conn);
            cmd.Parameters.AddWithValue("playerId", playerId);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                abilities.Add(new AbilityData
                {
                    AbilityId = reader.GetString(0),
                    Name = reader.GetString(1),
                    Description = reader.IsDBNull(2) ? null : reader.GetString(2),
                    IconPath = reader.IsDBNull(3) ? null : reader.GetString(3),
                    Cooldown = reader.GetFloat(4),
                    ManaCost = reader.GetInt32(5),
                    Range = reader.GetInt32(6),
                    IsAutoAttack = reader.GetBoolean(7),
                    SlotIndex = reader.IsDBNull(8) ? null : reader.GetInt32(8)
                });
            }

            Console.WriteLine($"[AbilityRepository] Loaded {abilities.Count} abilities for {playerId}");
            return abilities;
        }
    }
}