using AmberBackend.Movement;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace AmberBackend.Combat
{
    /// <summary>
    /// One link of an ability's chain. Properties are filled from ability_steps.params (snake_case).
    /// To add a new kind, write a subclass and register it in Types.
    /// </summary>
    public abstract class AbilityStep
    {
        public static readonly Dictionary<string, Type> Types = new()
        {
            ["select_target"] = typeof(SelectTargetStep),
            ["cast_time"] = typeof(CastTimeStep),
            ["projectile"] = typeof(ProjectileStep),
            ["damage"] = typeof(DamageStep),
            ["splash"] = typeof(SplashStep),
        };

        /// <summary>
        /// Mana and cooldown are spent just before the first step that has this set.
        /// </summary>
        public virtual bool SpendsCost => true;

        /// <summary>
        /// Returns false to stop the chain. Set cast.ResumeAt to continue with the next step later.
        /// </summary>
        public abstract bool Execute(AbilityCast cast, CombatService combat);
    }

    /// <summary>
    /// Checks that the target is a valid one, in the ability's range and in clear view.
    /// </summary>
    public class SelectTargetStep : AbilityStep
    {
        public TargetFilter Targets { get; set; } = TargetFilter.Enemies;
        public bool LineOfSight { get; set; } = true;   // obstacles between caster and target block it

        public override bool SpendsCost => false;

        public override bool Execute(AbilityCast cast, CombatService combat)
        {
            return combat.Distance(cast.SourceId, cast.TargetId) <= cast.Ability.Range && IsValid(cast, combat);
        }

        /// <summary>
        /// Everything except range. Also checked when a cast finishes.
        /// </summary>
        public bool IsValid(AbilityCast cast, CombatService combat)
        {
            return combat.IsEligible(Targets, cast.SourceStats, cast.TargetId)
                && ReferenceEquals(combat.GetStats(cast.TargetId), cast.TargetStats)
                && (!LineOfSight || combat.HasLineOfSight(cast.SourceId, cast.TargetId));
        }
    }

    /// <summary>
    /// The caster has to stand still this long. Moving cancels the ability without spending anything.
    /// </summary>
    public class CastTimeStep : AbilityStep
    {
        [JsonProperty(Required = Required.Always)] public float Seconds { get; set; }

        public override bool SpendsCost => false;

        public override bool Execute(AbilityCast cast, CombatService combat)
        {
            cast.ResumeAt = DateTime.UtcNow.AddSeconds(Seconds);
            cast.IsCasting = true;
            combat.BroadcastAroundEntity(cast.SourceId, new AbilityCastMessage
            {
                sourceId = cast.SourceId,
                targetId = cast.TargetId,
                abilityId = cast.Ability.AbilityId,
                duration = Seconds
            });
            return true;
        }
    }

    /// <summary>
    /// Flies to the target and always reaches it. The rest of the chain runs on impact.
    /// </summary>
    public class ProjectileStep : AbilityStep
    {
        [JsonProperty(Required = Required.Always)] public float Speed { get; set; }   // tiles per second
        [JsonProperty(Required = Required.Always)] public string Prefab { get; set; } // what the client shows

        public override bool Execute(AbilityCast cast, CombatService combat)
        {
            float duration = combat.Distance(cast.SourceId, cast.TargetId) / Speed;
            cast.ResumeAt = DateTime.UtcNow.AddSeconds(duration);
            combat.BroadcastAroundEntity(cast.SourceId, new ProjectileMessage
            {
                sourceId = cast.SourceId,
                targetId = cast.TargetId,
                abilityId = cast.Ability.AbilityId,
                prefab = Prefab,
                duration = duration
            });
            return true;
        }
    }

    /// <summary>
    /// Damages the ability's target.
    /// </summary>
    public class DamageStep : AbilityStep
    {
        [JsonProperty(Required = Required.Always)] public int Amount { get; set; }
        public float AttackPowerScaling { get; set; }   // share of the caster's attack power added to Amount
        public TargetFilter Targets { get; set; } = TargetFilter.Enemies;

        public override bool Execute(AbilityCast cast, CombatService combat)
        {
            // The target may have died, left or become immune while a projectile was flying
            if (ReferenceEquals(combat.GetStats(cast.TargetId), cast.TargetStats)
                && combat.IsEligible(Targets, cast.SourceStats, cast.TargetId))
            {
                combat.DealDamage(cast, cast.TargetId, Amount, AttackPowerScaling);
            }
            return true;
        }
    }

    /// <summary>
    /// Damages everyone eligible around the target, but not the target itself.
    /// </summary>
    public class SplashStep : AbilityStep
    {
        [JsonProperty(Required = Required.Always)] public int Radius { get; set; }    // 1 = the 8 tiles around the target
        [JsonProperty(Required = Required.Always)] public int Amount { get; set; }
        public float AttackPowerScaling { get; set; }
        public TargetFilter Targets { get; set; } = TargetFilter.Enemies;

        public override bool Execute(AbilityCast cast, CombatService combat)
        {
            foreach (var entityId in combat.GetEntitiesAround(cast.TargetPosition, Radius))
            {
                if (entityId != cast.TargetId && combat.IsEligible(Targets, cast.SourceStats, entityId))
                    combat.DealDamage(cast, entityId, Amount, AttackPowerScaling);
            }
            return true;
        }
    }

    /// <summary>
    /// Who a step may affect, seen from the caster.
    /// </summary>
    public enum TargetFilter
    {
        Enemies,
        Allies,   // includes the caster
        Self
    }

    /// <summary>
    /// One use of an ability, from the start until its last step.
    /// </summary>
    public class AbilityCast
    {
        public AbilityDefinition Ability { get; set; }
        public string SourceId { get; set; }
        public PlayerStats SourceStats { get; set; }
        public string TargetId { get; set; }
        public PlayerStats TargetStats { get; set; }
        public TilePosition StartPosition { get; set; }    // where the caster stood
        public TilePosition TargetPosition { get; set; }   // last known

        public int NextStep { get; set; }
        public DateTime ResumeAt { get; set; } = DateTime.MinValue;
        public bool IsCasting { get; set; }                // in a cast_time step, moving cancels it
        public bool CostSpent { get; set; }
    }
}
