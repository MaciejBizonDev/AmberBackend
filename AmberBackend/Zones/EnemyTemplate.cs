using AmberBackend.AI;

namespace AmberBackend.Zones
{
    /// <summary>
    /// Defines what an enemy IS - stats and behavior.
    /// Loaded from the enemy_templates table.
    /// </summary>
    public class EnemyTemplate
    {
        public string TemplateId { get; set; }
        public string DisplayName { get; set; }
        public int MaxHp { get; set; }
        public int AttackPower { get; set; }
        public float Speed { get; set; }

        // Tiles per second. Null = use Speed, 0 = doesn't move in that mode.
        public float? PatrolSpeed { get; set; }
        public float? ChaseSpeed { get; set; }
        public float? FleeSpeed { get; set; }

        // Percent of the maximum per second. 0 = no regeneration.
        public float HpRegen { get; set; }
        public float ManaRegen { get; set; }

        public AIBehaviorType AIBehavior { get; set; }
        public float RespawnTime { get; set; }
        public int AggroRange { get; set; }
        public string ModelId { get; set; }
    }
}