using AmberBackend.Combat;
using AmberBackend.Movement;
using System.Collections.Generic;
using System.Linq;

namespace AmberBackend.AI
{
    public class AIContext
    {
        // Entity info
        public string EntityId { get; set; }
        public TilePosition CurrentPosition { get; set; }
        public PlayerStats Stats { get; set; }

        // Target info
        public string TargetPlayerId { get; set; }
        public TilePosition TargetPosition { get; set; }
        public bool HasTarget => !string.IsNullOrEmpty(TargetPlayerId) && TargetPosition != null;

        // Combat state (see ResetCombat)
        public TilePosition EngagedAt { get; set; }   // where the current fight started, null = not fighting
        public bool HasFled { get; set; }             // already fled in this fight
        public bool EndCombat { get; set; }           // set to give up on the current target
        public bool IsReturning { get; set; }         // walking back to EngagedAt, ignores players
        public bool IsFighting => EngagedAt != null && HasTarget && !IsReturning;
        public Dictionary<string, float> UnreachableUntil { get; } = new Dictionary<string, float>(); // player id -> when to check again

        // Services
        public MovementService MovementService { get; set; }
        public CombatService CombatService { get; set; }
        public GridAStarPathfinder Pathfinder { get; set; }
        public NPCStateManager StateManager { get; set; } // NEW
        public WebSocketServer WebSocketServer { get; set; } // NEW
        public string ZoneId { get; set; } // NEW

        // AI config
        public TilePosition SpawnPosition { get; set; }
        public int AggroRange { get; set; } = 5;
        public int ChaseRange => System.Math.Max(AggroRange * 2, 10);   // target is lost beyond this
        public int AttackRange { get; set; } = 1;
        public float FleeHealthThreshold { get; set; } = 0.2f;
        public float PatrolSpeed { get; set; }   // tiles/second, also used for wandering; 0 = doesn't move
        public float ChaseSpeed { get; set; }
        public float FleeSpeed { get; set; }
        public List<TilePosition> PatrolPath { get; set; } // NEW

        // Abilities
        public List<AIAbility> Abilities { get; set; } = new List<AIAbility>();

        public bool CanFight => Abilities.Count > 0;

        // Runtime state
        public StepTimer StepTimer { get; } = new StepTimer(); // Shared by all actions, so switching behavior can't overlap steps
        public float CurrentTime { get; set; } = 0f;

        // Helper methods
        public AIAbility GetAbility(string abilityId)
        {
            return Abilities.FirstOrDefault(a => a.AbilityId == abilityId);
        }

        public bool IsAbilityReady(string abilityId)
        {
            var ability = GetAbility(abilityId);
            return ability != null && ability.IsReady(CurrentTime);
        }
    }
}