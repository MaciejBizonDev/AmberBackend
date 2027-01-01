using AmberBackend.Movement;
using System;
using System.Collections.Generic;

namespace AmberBackend.AI.Actions
{
    /// <summary>
    /// Patrol along a predefined path, only on walkable tiles.
    /// If the direct way to a waypoint is blocked (e.g. after a chase), find a path around.
    /// If there is none, skip to the next waypoint.
    /// </summary>
    public class PatrolAction : BehaviorNode
    {
        private const float WaitTimeAtWaypoint = 2f;
        private const float TickSeconds = 0.1f;    // AI tick interval

        private List<TilePosition> _patrolPath;
        private int _currentWaypointIndex = 0;
        private float _waitTimer = 0f;
        private List<TilePosition> _detour;   // steps around an obstacle to the current waypoint

        public override NodeStatus Execute(AIContext context)
        {
            // No patrol path, or can't move - just idle
            if (context.PatrolSpeed <= 0f || context.PatrolPath == null || context.PatrolPath.Count == 0)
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
            if (!context.StepTimer.IsReady)
                return NodeStatus.Running;

            var targetWaypoint = _patrolPath[_currentWaypointIndex];

            // Already at waypoint? Wait here, then head to the next one
            if (context.CurrentPosition.X == targetWaypoint.X &&
                context.CurrentPosition.Y == targetWaypoint.Y)
            {
                _detour = null;
                _waitTimer = WaitTimeAtWaypoint;
                AdvanceWaypoint();
                return NodeStatus.Running;
            }

            // Move toward waypoint; if it can't be reached, give up on this waypoint
            if (!MoveTowardWaypoint(context, targetWaypoint))
            {
                Console.WriteLine($"[AI:{context.EntityId}] Patrol waypoint ({targetWaypoint.X},{targetWaypoint.Y}) blocked, skipping");
                _waitTimer = WaitTimeAtWaypoint;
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
        /// If both are blocked, follow a path around. Returns false if there is none.
        /// </summary>
        private bool MoveTowardWaypoint(AIContext context, TilePosition waypoint)
        {
            if (_detour != null && _detour.Count > 0)
                return FollowDetour(context);

            int dx = Math.Sign(waypoint.X - context.CurrentPosition.X);
            int dy = Math.Sign(waypoint.Y - context.CurrentPosition.Y);

            bool xFirst = Math.Abs(waypoint.X - context.CurrentPosition.X) >=
                          Math.Abs(waypoint.Y - context.CurrentPosition.Y);

            var stepX = dx != 0 ? new TilePosition(context.CurrentPosition.X + dx, context.CurrentPosition.Y) : null;
            var stepY = dy != 0 ? new TilePosition(context.CurrentPosition.X, context.CurrentPosition.Y + dy) : null;

            float stepDuration = 1f / context.PatrolSpeed;
            var first = xFirst ? stepX : stepY;
            var second = xFirst ? stepY : stepX;

            if (first != null && AIMove.TryStep(context, first, stepDuration))
                return true;

            if (second != null && AIMove.TryStep(context, second, stepDuration))
                return true;

            var walkability = context.MovementService.GetWalkability();
            if (!walkability.IsWalkable(waypoint))
                return false;

            _detour = context.Pathfinder.FindPath(context.CurrentPosition, waypoint, walkability);
            if (_detour.Count < 2)
                return false;

            _detour.RemoveAt(0);   // the tile we're standing on
            return FollowDetour(context);
        }

        private bool FollowDetour(AIContext context)
        {
            var next = _detour[0];
            _detour.RemoveAt(0);

            if (AIMove.TryStep(context, next, 1f / context.PatrolSpeed))
                return true;

            _detour = null;
            return false;
        }

        public override void Reset()
        {
            _waitTimer = 0f;
            _detour = null;
        }
    }
}