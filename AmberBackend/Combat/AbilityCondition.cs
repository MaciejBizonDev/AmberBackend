using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace AmberBackend.Combat
{
    /// <summary>
    /// What conditions can look at when an ability is about to be used.
    /// </summary>
    public class ConditionContext
    {
        public PlayerStats Source { get; set; }
        public PlayerStats Target { get; set; }
        public int Distance { get; set; }   // tiles between them
    }

    /// <summary>
    /// One requirement for using an ability, e.g. {"type": "target_hp_below", "value": 20}.
    /// To add a new kind, add a line to Checks.
    /// </summary>
    public class AbilityCondition
    {
        [JsonProperty(Required = Required.Always)] public string Type { get; set; }
        [JsonProperty(Required = Required.Always)] public float Value { get; set; }

        // Health and mana are in percent of the maximum, distances in tiles. "below" and "within" include the value.
        private static readonly Dictionary<string, Func<ConditionContext, float, bool>> Checks = new()
        {
            ["self_hp_below"] = (c, v) => Percent(c.Source.Hp, c.Source.MaxHp) <= v,
            ["self_hp_above"] = (c, v) => Percent(c.Source.Hp, c.Source.MaxHp) > v,
            ["self_mana_below"] = (c, v) => Percent(c.Source.Mana, c.Source.MaxMana) <= v,
            ["self_mana_above"] = (c, v) => Percent(c.Source.Mana, c.Source.MaxMana) > v,
            ["target_hp_below"] = (c, v) => Percent(c.Target.Hp, c.Target.MaxHp) <= v,
            ["target_hp_above"] = (c, v) => Percent(c.Target.Hp, c.Target.MaxHp) > v,
            ["target_within"] = (c, v) => c.Distance <= v,
            ["target_beyond"] = (c, v) => c.Distance > v,
        };

        public static bool IsKnown(string type) => Checks.ContainsKey(type);

        public bool IsMet(ConditionContext context) => Checks[Type](context, Value);

        private static float Percent(int value, int max) => max > 0 ? 100f * value / max : 0f;
    }
}
