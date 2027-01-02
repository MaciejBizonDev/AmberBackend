using AmberBackend.Movement;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AmberBackend.Combat
{
    public class CombatService
    {
        private readonly Dictionary<string, PlayerStats> _entityStats = new();
        private readonly Dictionary<string, Dictionary<string, DateTime>> _cooldowns = new();
        private readonly MovementService _movementService;
        private readonly IReadOnlyDictionary<string, AbilityDefinition> _abilities;

        // Abilities waiting for a cast time or projectile. Players use abilities from their
        // connection's thread, enemies from the zone loop, hence the lock.
        private readonly List<AbilityCast> _runningCasts = new();
        private readonly object _abilityLock = new();

        private WebSocketServer _webSocketServer;
        private string _zoneId;

        public event Action<AbilityResultMessage> OnAbilityResult;
        public event Action<StatsUpdateMessage> OnStatsUpdate;
        public event Action<CooldownMessage> OnCooldownStart;

        public CombatService(MovementService movementService, IReadOnlyDictionary<string, AbilityDefinition> abilities)
        {
            _abilities = abilities;
            _movementService = movementService;
        }

        public void SetBroadcaster(WebSocketServer webSocketServer, string zoneId)
        {
            _webSocketServer = webSocketServer;
            _zoneId = zoneId;
        }

        public void RegisterEntity(string entityId, PlayerStats stats = null)
        {
            _entityStats[entityId] = stats ?? new PlayerStats { PlayerId = entityId };
            _cooldowns[entityId] = new Dictionary<string, DateTime>();

            Console.WriteLine($"[CombatService] Registered entity {entityId} with {_entityStats[entityId].Hp}/{_entityStats[entityId].MaxHp} HP");
        }

        public PlayerStats GetStats(string entityId)
        {
            return _entityStats.TryGetValue(entityId, out var stats) ? stats : null;
        }

        /// <summary>
        /// Start using an ability. Returns false if that isn't possible right now.
        /// Abilities with a cast time or projectile finish later, in TickAbilities.
        /// </summary>
        public bool UseAbility(string sourceId, string abilityId, string targetId)
        {
            lock (_abilityLock)
            {
                var ability = GetAbility(abilityId);
                if (ability == null)
                {
                    Console.WriteLine($"[Combat] Unknown ability: {abilityId}");
                    return false;
                }

                // Always the server's own positions, never what the caller claims
                var sourcePosition = _movementService.GetEntityPosition(sourceId);
                var targetPosition = _movementService.GetEntityPosition(targetId);
                var sourceStats = GetStats(sourceId);
                var targetStats = GetStats(targetId);

                if (sourcePosition == null || targetPosition == null || sourceStats == null || targetStats == null)
                    return false;

                if (sourceStats.IsDead || IsCasting(sourceId) || IsOnCooldown(sourceId, abilityId) || sourceStats.Mana < ability.ManaCost)
                    return false;

                var conditionContext = new ConditionContext
                {
                    Source = sourceStats,
                    Target = targetStats,
                    Distance = Distance(sourceId, targetId)
                };
                if (!ability.Conditions.All(c => c.IsMet(conditionContext)))
                    return false;

                return RunSteps(new AbilityCast
                {
                    Ability = ability,
                    SourceId = sourceId,
                    SourceStats = sourceStats,
                    TargetId = targetId,
                    TargetStats = targetStats,
                    StartPosition = sourcePosition,
                    TargetPosition = targetPosition
                });
            }
        }

        /// <summary>
        /// Continue abilities whose cast time or projectile flight is over, and cancel interrupted casts.
        /// </summary>
        public void TickAbilities()
        {
            lock (_abilityLock)
            {
                foreach (var cast in _runningCasts.ToList())
                {
                    if (cast.IsCasting && IsInterrupted(cast))
                    {
                        Cancel(cast);
                        continue;
                    }

                    if (DateTime.UtcNow < cast.ResumeAt)
                        continue;

                    if (cast.IsCasting && !CanFinishCast(cast))
                    {
                        Cancel(cast);
                        continue;
                    }

                    _runningCasts.Remove(cast);
                    cast.IsCasting = false;
                    try
                    {
                        RunSteps(cast);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Combat] Error running {cast.Ability.AbilityId} of {cast.SourceId}: {ex.Message}");
                    }
                }
            }
        }

        public bool IsCasting(string entityId)
        {
            lock (_abilityLock)
            {
                return _runningCasts.Any(c => c.IsCasting && c.SourceId == entityId);
            }
        }

        private bool RunSteps(AbilityCast cast)
        {
            while (cast.NextStep < cast.Ability.Steps.Count)
            {
                cast.TargetPosition = _movementService.GetEntityPosition(cast.TargetId) ?? cast.TargetPosition;

                var step = cast.Ability.Steps[cast.NextStep++];
                if (step.SpendsCost && !cast.CostSpent)
                {
                    cast.CostSpent = true;
                    cast.SourceStats.Mana = Math.Max(0, cast.SourceStats.Mana - cast.Ability.ManaCost);
                    StartCooldown(cast.SourceId, cast.Ability.AbilityId, cast.Ability.Cooldown);
                }

                if (!step.Execute(cast, this))
                    return false;

                if (cast.ResumeAt > DateTime.UtcNow)
                {
                    _runningCasts.Add(cast);
                    return true;
                }
                cast.IsCasting = false;
            }
            return true;
        }

        private bool IsInterrupted(AbilityCast cast)
        {
            return cast.SourceStats.IsDead
                || !ReferenceEquals(GetStats(cast.SourceId), cast.SourceStats)
                || _movementService.GetEntityPosition(cast.SourceId) != cast.StartPosition;
        }

        private bool CanFinishCast(AbilityCast cast)
        {
            return cast.SourceStats.Mana >= cast.Ability.ManaCost
                && cast.Ability.Steps.Take(cast.NextStep).OfType<SelectTargetStep>().All(s => s.IsValid(cast, this));
        }

        private void Cancel(AbilityCast cast)
        {
            _runningCasts.Remove(cast);
            _movementService.BroadcastAround(cast.StartPosition, new AbilityCastCancelledMessage
            {
                sourceId = cast.SourceId,
                abilityId = cast.Ability.AbilityId
            });
        }

        // ============================================================
        // Used by ability steps
        // ============================================================

        public bool IsEligible(TargetFilter filter, PlayerStats source, string targetId)
        {
            var target = GetStats(targetId);
            if (target == null || target.IsDead || _movementService.GetEntityPosition(targetId) == null)
                return false;

            return filter switch
            {
                TargetFilter.Self => ReferenceEquals(source, target),
                TargetFilter.Allies => source.Team == target.Team,
                TargetFilter.Enemies => target.IsAttackable && source.Team != target.Team
                    && source.Team != Team.Neutral && target.Team != Team.Neutral,
                _ => false
            };
        }

        /// <summary>
        /// Distance in tiles, diagonals count as 1. int.MaxValue if either isn't in the zone.
        /// </summary>
        public int Distance(string fromId, string toId)
        {
            var from = _movementService.GetEntityPosition(fromId);
            var to = _movementService.GetEntityPosition(toId);
            return from == null || to == null ? int.MaxValue : Distance(from, to);
        }

        private static int Distance(TilePosition a, TilePosition b)
        {
            return Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        public bool HasLineOfSight(string fromId, string toId)
        {
            var from = _movementService.GetEntityPosition(fromId);
            var to = _movementService.GetEntityPosition(toId);
            return from != null && to != null && _movementService.GetWalkability().HasLineOfSight(from, to);
        }

        public List<string> GetEntitiesAround(TilePosition center, int radius)
        {
            return _entityStats.Keys
                .Where(id => _movementService.GetEntityPosition(id) is { } position && Distance(position, center) <= radius)
                .ToList();
        }

        public void BroadcastAroundEntity(string entityId, object message)
        {
            _movementService.BroadcastAroundEntity(entityId, message);
        }

        public void DealDamage(AbilityCast cast, string targetId, int amount, float attackPowerScaling)
        {
            var stats = GetStats(targetId);

            // If this kills the target, the zone removes it inside OnAbilityResult, so get its position first
            var position = _movementService.GetEntityPosition(targetId);

            float variance = 0.9f + (float)Random.Shared.NextDouble() * 0.2f;
            int damage = (int)((amount + (int)(cast.SourceStats.AttackPower * attackPowerScaling)) * variance);

            stats.TakeDamage(damage);
            stats.EnterCombat();
            cast.SourceStats.EnterCombat();

            var outcome = stats.IsDead ? " [KILLED]" : "";
            Console.WriteLine($"[Combat] {cast.SourceId} -> {targetId}: {cast.Ability.AbilityId} {damage}dmg (HP {stats.Hp}/{stats.MaxHp}){outcome}");

            var result = new AbilityResultMessage
            {
                sourceId = cast.SourceId,
                targetId = targetId,
                abilityId = cast.Ability.AbilityId,
                damage = damage,
                newTargetHp = stats.Hp,
                newTargetMaxHp = stats.MaxHp,
                wasKilled = stats.IsDead,
                resultType = "hit"
            };
            OnAbilityResult?.Invoke(result);
            _movementService.BroadcastAround(position, result);

            if (GetStats(targetId) == null)
                return; // died and was removed - entity_died covers it

            _movementService.BroadcastAround(position, new StatsUpdateMessage
            {
                playerId = targetId,
                hp = stats.Hp,
                maxHp = stats.MaxHp,
                mana = stats.Mana,
                maxMana = stats.MaxMana,
                level = stats.Level
            });
        }

        private void StartCooldown(string playerId, string abilityId, float duration)
        {
            var expiresAt = DateTime.UtcNow.AddSeconds(duration);
            _cooldowns[playerId][abilityId] = expiresAt;

            OnCooldownStart?.Invoke(new CooldownMessage
            {
                playerId = playerId,
                abilityId = abilityId,
                duration = duration
            });

            // Cooldowns only matter to the player who used the ability
            if (_webSocketServer != null && !string.IsNullOrEmpty(_zoneId))
            {
                _webSocketServer.SendToPlayer(playerId, new CooldownMessage
                {
                    playerId = playerId,
                    abilityId = abilityId,
                    duration = duration
                });
            }
        }

        private bool IsOnCooldown(string playerId, string abilityId)
        {
            if (!_cooldowns.TryGetValue(playerId, out var playerCooldowns))
                return false;

            if (!playerCooldowns.TryGetValue(abilityId, out var expiresAt))
                return false;

            return DateTime.UtcNow < expiresAt;
        }

        /// <summary>
        /// Full health and mana, no cooldowns. Tells nearby players about it.
        /// </summary>
        public void RestoreEntity(string entityId)
        {
            if (!_entityStats.TryGetValue(entityId, out var stats))
                return;

            stats.Hp = stats.MaxHp;
            stats.Mana = stats.MaxMana;
            _cooldowns[entityId].Clear();

            _movementService.BroadcastAroundEntity(entityId, new StatsUpdateMessage
            {
                playerId = entityId,
                hp = stats.Hp,
                maxHp = stats.MaxHp,
                mana = stats.Mana,
                maxMana = stats.MaxMana,
                level = stats.Level
            });
        }

        public void RemoveEntity(string entityId)
        {
            _entityStats.Remove(entityId);
            _cooldowns.Remove(entityId);
            Console.WriteLine($"[CombatService] Removed entity {entityId}");
        }

        public void EnterCombat(string entityId)
        {
            GetStats(entityId)?.EnterCombat();
        }

        /// <summary>
        /// Ids of entities that regenerated since the last call.
        /// </summary>
        public List<string> TakeRegenerated()
        {
            var regenerated = _entityStats.Where(e => e.Value.HasRegenerated).Select(e => e.Key).ToList();
            foreach (var entityId in regenerated)
                _entityStats[entityId].HasRegenerated = false;
            return regenerated;
        }

        public AbilityDefinition GetAbility(string abilityId)
        {
            return abilityId != null && _abilities.TryGetValue(abilityId, out var ability) ? ability : null;
        }

        public void TickRegen(float deltaSeconds)
        {
            foreach (var stats in _entityStats.Values)
            {
                if (stats.IsDead) continue;

                stats.Regenerate(deltaSeconds);
            }
        }
    }
}