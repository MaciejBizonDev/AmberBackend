using AmberBackend.Movement;
using System;
using System.Collections.Generic;

namespace AmberBackend.AI.Actions
{
    /// <summary>
    /// Patrol along a predefined path, only on walkable tiles.
    /// If a waypoint can't be reached (blocked both ways), skip to the next one.
    /// </summary>
    public class PatrolAction : BehaviorNode
    {
        private const float WaitTimeAtWaypoint = 2f;
        private const float StepDuration = 0.5f;   // 2 tiles/second, matches the client animation
        private const float TickSeconds = 0.1f;    // AI tick interval

        private List<TilePosition> _patrolPath;
        private int _currentWaypointIndex = 0;
        private float _waitTimer = 0f;
        private float _moveCooldown = 0f;

        public override NodeStatus Execute(AIContext context)
        {
            // No patrol path - just idle
            if (context.PatrolPath == null || context.PatrolPath.Count == 0)
            {
                return NodeStatus.Success;
            }

            _patrolPath = context.PatrolPath;
            if (_currentWaypointIndex >= _patrolPath.Count)
                _currentWaypointIndex = 0;

            // Waiting at waypoint?
            if (_waitTimer > 0f)
            {
                _waitTimer -= TickSeconds;
                return NodeStatus.Running;
            }

            // Wait for the previous step's animation to finish
            if (_moveCooldown > 0f)
            {
                _moveCooldown -= TickSeconds;
                return NodeStatus.Running;
            }

            var targetWaypoint = _patrolPath[_currentWaypointIndex];

            // Already at waypoint? Wait here, then head to the next one
            if (context.CurrentPosition.X == targetWaypoint.X &&
                context.CurrentPosition.Y == targetWaypoint.Y)
            {
                _waitTimer = WaitTimeAtWaypoint;
                AdvanceWaypoint();
                return NodeStatus.Running;
            }

            // Move toward waypoint; if blocked both ways, give up on this waypoint
            if (!MoveTowardWaypoint(context, targetWaypoint))
            {
                Console.WriteLine($"[AI:{context.EntityId}] Patrol waypoint ({targetWaypoint.X},{targetWaypoint.Y}) blocked, skipping");
                AdvanceWaypoint();
            }

            return NodeStatus.Running;
        }

        private void AdvanceWaypoint()
        {
            _currentWaypointIndex = (_currentWaypointIndex + 1) % _patrolPath.Count;
        }

        /// <summary>
        /// One step toward the waypoint: try the longer axis first, then the other.
        /// Returns false if both are blocked.
        /// </summary>
        private bool MoveTowardWaypoint(AIContext context, TilePosition waypoint)
        {
            int dx = Math.Sign(waypoint.X - context.CurrentPosition.X);
            int dy = Math.Sign(waypoint.Y - context.CurrentPosition.Y);

            bool xFirst = Math.Abs(waypoint.X - context.CurrentPosition.X) >=
                          Math.Abs(waypoint.Y - context.CurrentPosition.Y);

            var stepX = dx != 0 ? new TilePosition(context.CurrentPosition.X + dx, context.CurrentPosition.Y) : null;
            var stepY = dy != 0 ? new TilePosition(context.CurrentPosition.X, context.CurrentPosition.Y + dy) : null;

            var first = xFirst ? stepX : stepY;
            var second = xFirst ? stepY : stepX;

            if (first != null && AIMove.TryStep(context, first, StepDuration))
            {
                _moveCooldown = StepDuration;
                return true;
            }

            if (second != null && AIMove.TryStep(context, second, StepDuration))
            {
                _moveCooldown = StepDuration;
                return true;
            }

            return false;
        }

        public override void Reset()
        {
            _waitTimer = 0f;
            _moveCooldown = 0f;
        }
    }
}