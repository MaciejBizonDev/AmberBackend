using AmberBackend.Movement;
using System;
using System.Collections.Generic;

namespace AmberBackend.AI.Actions
{
    /// <summary>
    /// Ends a fight: when the target is lost, the enemy was led too far away, or something set
    /// context.EndCombat, walk back to
    /// where the fight started, immune and ignoring players, then restore health, mana and cooldowns.
    /// Must be the first child of a fighting enemy's tree. Fails when there is nothing to reset.
    /// </summary>
    public class ResetCombat : BehaviorNode
    {
        private const int MaxDistanceFromStart = 20;   // tiles an enemy can be led away from where the fight started

        private List<TilePosition> _path;

        public override NodeStatus Execute(AIContext context)
        {
            if (!context.IsReturning)
            {
                if (context.HasTarget && !context.EndCombat && !IsTooFarFromStart(context))
                {
                    context.EngagedAt ??= context.CurrentPosition;
                    return NodeStatus.Failure;
                }

                context.EndCombat = false;
                if (context.EngagedAt == null)
                    return NodeStatus.Failure;

                StartReturning(context);
            }

            // Wait for the previous step's animation to finish
            if (!context.StepTimer.IsReady)
                return NodeStatus.Running;

            if (context.CurrentPosition == context.EngagedAt || !StepBack(context))
            {
                Finish(context);
                return NodeStatus.Success;
            }

            return NodeStatus.Running;
        }

        private static bool IsTooFarFromStart(AIContext context)
        {
            return context.EngagedAt != null && Math.Max(
                Math.Abs(context.CurrentPosition.X - context.EngagedAt.X),
                Math.Abs(context.CurrentPosition.Y - context.EngagedAt.Y)) > MaxDistanceFromStart;
        }

        private void StartReturning(AIContext context)
        {
            context.IsReturning = true;
            context.TargetPlayerId = null;
            context.TargetPosition = null;
            SetAttackable(context, false);
            _path = null;
            Console.WriteLine($"[AI:{context.EntityId}] Combat ended, returning to {context.EngagedAt}");
        }

        /// <summary>
        /// One step back. Returns false if there is no way back, so the enemy resets where it is.
        /// </summary>
        private bool StepBack(AIContext context)
        {
            float speed = Math.Max(context.ChaseSpeed, context.PatrolSpeed);
            if (speed <= 0f)
                return false;

            if (_path == null || _path.Count == 0)
            {
                _path = context.Pathfinder.FindPath(
                    context.CurrentPosition, context.EngagedAt, context.MovementService.GetWalkability());

                if (_path.Count < 2)
                    return false;

                _path.RemoveAt(0);   // the tile we're standing on
            }

            var next = _path[0];
            _path.RemoveAt(0);
            return AIMove.TryStep(context, next, 1f / speed);
        }

        private static void Finish(AIContext context)
        {
            context.CombatService.RestoreEntity(context.EntityId);
            foreach (var ability in context.Abilities)
                ability.ResetCooldown();

            SetAttackable(context, true);
            context.EngagedAt = null;
            context.HasFled = false;
            context.IsReturning = false;
            Console.WriteLine($"[AI:{context.EntityId}] Combat reset");
        }

        private static void SetAttackable(AIContext context, bool attackable)
        {
            var stats = context.CombatService.GetStats(context.EntityId);
            if (stats != null)
                stats.IsAttackable = attackable;
        }

        public override void Reset()
        {
            _path = null;
        }
    }
}
