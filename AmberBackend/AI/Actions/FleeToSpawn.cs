using AmberBackend.Movement;
using System;

namespace AmberBackend.AI.Actions
{
    /// <summary>
    /// Flee back to spawn position along a walkable path.
    /// </summary>
    public class FleeToSpawn : BehaviorNode
    {
        private System.Collections.Generic.List<TilePosition> _fleePath;

        public override NodeStatus Execute(AIContext context)
        {
            // Already at spawn?
            if (context.CurrentPosition.X == context.SpawnPosition.X &&
                context.CurrentPosition.Y == context.SpawnPosition.Y)
            {
                // Was already here, nothing to reset
                if (_fleePath == null)
                    return NodeStatus.Success;

                context.EndCombat = true;
                context.TargetPlayerId = null;
                context.TargetPosition = null;
                _fleePath = null;
                Console.WriteLine($"[AI:{context.EntityId}] Reached spawn, resetting");
                return NodeStatus.Success;
            }

            // Can't flee - let the tree pick something else
            if (context.FleeSpeed <= 0f)
                return NodeStatus.Failure;

            // Wait for the previous step's animation to finish
            if (!context.StepTimer.IsReady)
                return NodeStatus.Running;

            // Calculate path to SPAWN (was wrongly pathing to the target player)
            if (_fleePath == null || _fleePath.Count == 0)
            {
                _fleePath = context.Pathfinder.FindPath(
                    context.CurrentPosition,
                    context.SpawnPosition,
                    context.MovementService.GetWalkability()
                );

                if (_fleePath == null || _fleePath.Count == 0)
                {
                    Console.WriteLine($"[AI:{context.EntityId}] Cannot find path to spawn!");
                    return NodeStatus.Failure;
                }

                // Remove first cell if it's our current position
                if (_fleePath[0].X == context.CurrentPosition.X &&
                    _fleePath[0].Y == context.CurrentPosition.Y)
                {
                    _fleePath.RemoveAt(0);
                }

                if (_fleePath.Count == 0)
                {
                    return NodeStatus.Success;
                }
            }

            var nextCell = _fleePath[0];

            // Already on the next cell? Drop it and continue next tick
            if (context.CurrentPosition.X == nextCell.X && context.CurrentPosition.Y == nextCell.Y)
            {
                _fleePath.RemoveAt(0);
                return _fleePath.Count == 0 ? NodeStatus.Success : NodeStatus.Running;
            }

            if (!TriggerMove(context, nextCell))
            {
                // Blocked (something changed since the path was made) - recalculate next tick
                _fleePath = null;
                return NodeStatus.Running;
            }

            _fleePath.RemoveAt(0);
            return NodeStatus.Running;
        }

        private bool TriggerMove(AIContext context, TilePosition to)
        {
            var from = context.CurrentPosition;
            float distance = Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y);
            float duration = distance / context.FleeSpeed;

            if (!AIMove.TryStep(context, to, duration))
                return false;

            Console.WriteLine($"[AI:{context.EntityId}] Fleeing to spawn: ({from.X},{from.Y}) -> ({to.X},{to.Y})");
            return true;
        }

        public override void Reset()
        {
            _fleePath = null;
        }
    }
}