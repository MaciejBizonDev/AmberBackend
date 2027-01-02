using System.Collections.Generic;

namespace AmberBackend.Combat
{
    /// <summary>
    /// An ability as the server runs it: its conditions must hold, then its steps run in order.
    /// Loaded from the abilities and ability_steps tables. Used by players and enemies alike.
    /// </summary>
    public class AbilityDefinition
    {
        public string AbilityId { get; set; }
        public float Cooldown { get; set; }
        public int ManaCost { get; set; }
        public int Range { get; set; }
        public List<AbilityCondition> Conditions { get; set; } = new List<AbilityCondition>();
        public List<AbilityStep> Steps { get; set; } = new List<AbilityStep>();
    }
}
