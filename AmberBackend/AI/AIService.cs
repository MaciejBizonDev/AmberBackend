using AmberBackend.AI.Actions;
using AmberBackend.AI.Composites;
using AmberBackend.AI.Conditions;
using AmberBackend.Combat;
using AmberBackend.Movement;
using AmberBackend.Zones;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AmberBackend.AI
{
    public class AIService
    {
        private readonly Dictionary<string, AIController> _aiControllers = new Dictionary<string, AIController>();
        private readonly MovementService _movementService;
        private readonly CombatService _combatService;
        private readonly GridAStarPathfinder _pathfinder;
        private readonly string _zoneId;
        private readonly NPCStateManager _stateManager;
        private readonly WebSocketServer _webSocketServer;
        private const float UnreachableRecheckSeconds = 1f;

        public AIService(
            MovementService movementService,
            CombatService combatService,
            GridAStarPathfinder pathfinder,
            string zoneId,
            NPCStateManager stateManager,
            WebSocketServer webSocketServer)
        {
            _movementService = movementService;
            _combatService = combatService;
            _pathfinder = pathfinder;
            _zoneId = zoneId;
            _stateManager = stateManager;
            _webSocketServer = webSocketServer;
        }

        public void RegisterEnemy(
            string enemyId,
            TilePosition spawnPosition,
            EnemyTemplate template,
            List<TilePosition> patrolPath = null)
        {
            var behaviorType = template.AIBehavior;
            var context = new AIContext
            {
                EntityId = enemyId,
                CurrentPosition = spawnPosition,
                SpawnPosition = spawnPosition,
                PatrolPath = patrolPath,
                MovementService = _movementService,
                CombatService = _combatService,
                Pathfinder = _pathfinder,
                StateManager = _stateManager,
                WebSocketServer = _webSocketServer,
                ZoneId = _zoneId,
                PatrolSpeed = template.PatrolSpeed ?? template.Speed,
                ChaseSpeed = template.ChaseSpeed ?? template.Speed,
                FleeSpeed = template.FleeSpeed ?? template.Speed,
                AttackRange = 1,
                FleeHealthThreshold = 0.2f
            };

            ConfigureAbilities(context, behaviorType);

            // Other types keep the default: they don't attack, but use it to notice players
            if (context.CanFight)
                context.AggroRange = template.AggroRange;

            var behaviorTree = CreateBehaviorTree(behaviorType);
            var controller = new AIController(enemyId, behaviorTree, context);

            _aiControllers[enemyId] = controller;

            Console.WriteLine($"[AIService:{_zoneId}] Registered AI for {enemyId} ({behaviorType})");
        }

        public void UnregisterEnemy(string enemyId)
        {
            if (_aiControllers.Remove(enemyId))
            {
                _stateManager.ClearNPCStates(enemyId);
                Console.WriteLine($"[AIService:{_zoneId}] Unregistered AI for {enemyId}");
            }
        }

        public void Tick(float deltaTime)
        {
            foreach (var controller in _aiControllers.Values)
            {
                try
                {
                    controller.Tick(deltaTime);

                    // Being chased counts as combat, even before the first hit
                    if (controller.Context.IsFighting)
                        _combatService.EnterCombat(controller.Context.TargetPlayerId);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[AIService:{_zoneId}] Error ticking {controller.EntityId}: {ex.Message}");
                }
            }
        }

        public void SetTarget(string enemyId, string targetPlayerId, TilePosition targetPosition)
        {
            if (_aiControllers.TryGetValue(enemyId, out var controller))
            {
                controller.Context.TargetPlayerId = targetPlayerId;
                controller.Context.TargetPosition = targetPosition;
                Console.WriteLine($"[AIService:{_zoneId}] {enemyId} acquired target {targetPlayerId}");
            }
        }

        public void NotifyPlayerNearby(string playerId, TilePosition playerPosition)
        {
            if (_combatService.GetStats(playerId)?.IsDead == true)
                return;

            foreach (var controller in _aiControllers.Values)
            {
                if (controller.Context.IsReturning)
                    continue;

                // If AI has THIS player as target, update their position
                if (controller.Context.TargetPlayerId == playerId)
                {
                    controller.Context.TargetPosition = playerPosition;

                    // Check leash: drop target if too far
                    int distance = ChebyshevDistance(playerPosition, controller.Context.CurrentPosition);
                    if (distance > controller.Context.ChaseRange)
                    {
                        Console.WriteLine($"[AIService:{_zoneId}] {controller.EntityId} lost target {playerId} (too far: {distance})");
                        controller.Context.TargetPlayerId = null;
                        controller.Context.TargetPosition = null;
                    }
                    continue;
                }

                // No target yet - check aggro range
                if (string.IsNullOrEmpty(controller.Context.TargetPlayerId))
                {
                    int distance = ChebyshevDistance(playerPosition, controller.Context.CurrentPosition);
                    if (distance <= controller.Context.AggroRange && CanEngage(controller.Context, playerId, playerPosition))
                    {
                        SetTarget(controller.EntityId, playerId, playerPosition);
                    }
                }
            }
        }

        /// <summary>
        /// Fighting enemies ignore players they have no path to.
        /// </summary>
        private static bool CanEngage(AIContext context, string playerId, TilePosition playerPosition)
        {
            if (!context.CanFight || ChebyshevDistance(playerPosition, context.CurrentPosition) <= context.AttackRange)
                return true;

            if (context.UnreachableUntil.TryGetValue(playerId, out var checkAgainAt))
            {
                if (context.CurrentTime < checkAgainAt)
                    return false;
                context.UnreachableUntil.Remove(playerId);
            }

            if (AIMove.FindChasePath(context, playerPosition).Count > 0)
                return true;

            context.UnreachableUntil[playerId] = context.CurrentTime + UnreachableRecheckSeconds;

            // Shot at from somewhere it can't reach: recover instead of being worn down
            if (context.Stats != null && context.Stats.Hp < context.Stats.MaxHp)
                context.EngagedAt ??= context.CurrentPosition;

            return false;
        }

        private static int ChebyshevDistance(TilePosition a, TilePosition b)
        {
            return Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        private void ConfigureAbilities(AIContext context, AIBehaviorType behaviorType)
        {
            switch (behaviorType)
            {
                case AIBehaviorType.MeleeAggressive:
                case AIBehaviorType.MeleeCowardly:
                    AddAbility(context, "basic_attack");
                    AddAbility(context, "power_strike");
                    break;

                case AIBehaviorType.RangedKiter:
                    AddAbility(context, "basic_attack");
                    break;

                case AIBehaviorType.Merchant:
                case AIBehaviorType.QuestGiver:
                case AIBehaviorType.Critter:
                case AIBehaviorType.PassivePatrol:
                case AIBehaviorType.Passive:
                    // No combat abilities
                    break;
            }
        }

        private void AddAbility(AIContext context, string abilityId)
        {
            var ability = _combatService.GetAbility(abilityId);
            if (ability == null)
            {
                Console.WriteLine($"[AIService:{_zoneId}] WARNING: {context.EntityId} has unknown ability '{abilityId}', skipping");
                return;
            }
            context.Abilities.Add(new AIAbility(abilityId, ability));
        }

        private BehaviorNode CreateBehaviorTree(AIBehaviorType behaviorType)
        {
            return behaviorType switch
            {
                AIBehaviorType.MeleeAggressive => CreateMeleeTree(),
                AIBehaviorType.MeleeCowardly => CreateMeleeTree(fleeBelowHealth: 0.2f),
                AIBehaviorType.Merchant => CreateMerchantTree(),
                AIBehaviorType.QuestGiver => CreateQuestGiverTree(),
                AIBehaviorType.Critter => CreateCritterTree(),
                AIBehaviorType.PassivePatrol => CreatePassivePatrolTree(),
                AIBehaviorType.Passive => CreatePassiveTree(),
                _ => CreatePassiveTree()
            };
        }

        /// <param name="fleeBelowHealth">Run away once per fight at this share of health. Null = fight to the death.</param>
        private BehaviorNode CreateMeleeTree(float? fleeBelowHealth = null)
        {
            var children = new List<BehaviorNode> { new ResetCombat() };

            if (fleeBelowHealth.HasValue)
            {
                children.Add(new Sequence(
                    new HasTarget(),
                    new IsHealthLow(fleeBelowHealth.Value),
                    new FleeThenReturn()
                ));
            }

            children.AddRange(new BehaviorNode[]
            {
                new Sequence(
                    new HasTarget(),
                    new IsPlayerInRange(1),
                    new IsHealthLow(0.5f),
                    new IsAbilityReady("power_strike"),
                    new UseAbility("power_strike")
                ),
                new Sequence(
                    new HasTarget(),
                    new IsPlayerInRange(1),
                    new IsAbilityReady("basic_attack"),
                    new UseAbility("basic_attack")
                ),
                new Sequence(
                    new HasTarget(),
                    new ChaseTarget()
                ),

                // Idle: Patrol if path exists
                new PatrolAction()
            });

            return new Selector(children.ToArray());
        }

        private BehaviorNode CreateMerchantTree()
        {
            return new Selector(
                new Sequence(
                    new IsPlayerNearby(3),
                    new FaceNearestPlayer()
                ),
                new IdleAction()
            );
        }

        private BehaviorNode CreateQuestGiverTree()
        {
            return new Selector(
                new Sequence(
                    new HasQuestForPlayer(),
                    new WaveAtPlayer()
                ),
                new Sequence(
                    new IsPlayerNearby(2),
                    new FaceNearestPlayer()
                ),
                new IdleAction()
            );
        }

        private BehaviorNode CreateCritterTree()
        {
            return new Selector(
                new Sequence(
                    new IsPlayerNearby(2),
                    new FleeToSpawn()
                ),
                new WanderAction()
            );
        }

        private BehaviorNode CreatePassivePatrolTree()
        {
            return new PatrolAction();
        }

        private BehaviorNode CreatePassiveTree()
        {
            return new IdleAction();
        }
    }
}

public enum AIBehaviorType
{
    // Combat
    MeleeAggressive,    // Fights to the death
    MeleeCowardly,      // At 20% health runs off for a while, then comes back to fight
    RangedKiter,
    Boss,

    // Non-Combat
    Merchant,
    QuestGiver,
    Critter,
    PassivePatrol,
    Passive
}
