using AmberBackend.Movement;
using System;
using System.Collections.Generic;

namespace AmberBackend.AI.Actions
{
    public class ChaseTarget : BehaviorNode
    {
        private TilePosition _lastTargetPosition;
        private List<TilePosition> _currentPath;
        private const float PathRetryDelay = 1f;
        private float _retryPathTime = 0f;

        public override NodeStatus Execute(AIContext context)
        {
            if (string.IsNullOrEmpty(context.TargetPlayerId) || context.TargetPosition == null)
                return NodeStatus.Failure;

            // Chebyshev distance
            int distance = Math.Max(
                Math.Abs(context.TargetPosition.X - context.CurrentPosition.X),
                Math.Abs(context.TargetPosition.Y - context.CurrentPosition.Y)
            );

            if (distance <= 1)
                return NodeStatus.Success;

            // Can't chase - hold position until the target is in range or lost
            if (context.ChaseSpeed <= 0f)
                return NodeStatus.Running;

            // No path last time: searching is expensive, so do something else for a moment
            if (context.CurrentTime < _retryPathTime)
                return NodeStatus.Failure;

            // Wait for the previous step's animation to finish
            if (!context.StepTimer.IsReady)
                return NodeStatus.Running;

            // Re-path if target moved or no path exists
            bool needsRepath = _currentPath == null ||
                              _currentPath.Count == 0 ||
                              _lastTargetPosition == null ||
                              Math.Abs(_lastTargetPosition.X - context.TargetPosition.X) +
                              Math.Abs(_lastTargetPosition.Y - context.TargetPosition.Y) > 2;

            if (needsRepath)
            {
                _currentPath = context.Pathfinder.FindPath(
                    context.CurrentPosition,
                    context.TargetPosition,
                    context.MovementService.GetWalkability()
                );

                _lastTargetPosition = new TilePosition(context.TargetPosition.X, context.TargetPosition.Y);

                if (_currentPath == null || _currentPath.Count == 0)
                {
                    Console.WriteLine($"[AI:{context.EntityId}] Cannot find path to {context.TargetPlayerId}");
                    _retryPathTime = context.CurrentTime + PathRetryDelay;
                    return NodeStatus.Failure;
                }

                if (_currentPath.Count > 0 &&
                    _currentPath[0].X == context.CurrentPosition.X &&
                    _currentPath[0].Y == context.CurrentPosition.Y)
                {
                    _currentPath.RemoveAt(0);
                }

                if (_currentPath.Count == 0)
                    return NodeStatus.Success;

                Console.WriteLine($"[AI:{context.EntityId}] Recalculated path to target ({_currentPath.Count} steps)");
            }

            var nextCell = _currentPath[0];

            int dx = Math.Abs(nextCell.X - context.CurrentPosition.X);
            int dy = Math.Abs(nextCell.Y - context.CurrentPosition.Y);

            if (dx + dy != 1)
            {
                Console.WriteLine($"[AI:{context.EntityId}] Invalid move detected, recalculating");
                _currentPath = null;
                return NodeStatus.Running;
            }

            // Trigger movement
            TriggerMove(context, context.CurrentPosition, nextCell);
            _currentPath?.RemoveAt(0);

            return NodeStatus.Running;
        }

        private void TriggerMove(AIContext context, TilePosition from, TilePosition to)
        {
            float distance = Math.Abs(to.X - from.X) + Math.Abs(to.Y - from.Y);
            float duration = distance / context.ChaseSpeed;

            if (!AIMove.TryStep(context, to, duration))
            {
                _currentPath = null;   // blocked: recalculate the path next tick
                return;
            }

            Console.WriteLine($"[AI:{context.EntityId}] Moving to chase: ({from.X},{from.Y}) -> ({to.X},{to.Y})");
        }

        public override void Reset()
        {
            _currentPath = null;
            _lastTargetPosition = null;
        }
    }
}