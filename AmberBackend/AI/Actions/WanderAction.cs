using AmberBackend.Movement;
using System;

namespace AmberBackend.AI.Actions
{
    /// <summary>
    /// Wander randomly around spawn point, only on walkable tiles.
    /// </summary>
    public class WanderAction : BehaviorNode
    {
        private const int MaxWanderDistance = 3;
        private const float StepDuration = 0.5f;   // 2 tiles/second, matches the client animation
        private const float TickSeconds = 0.1f;    // AI tick interval

        private TilePosition _wanderTarget;
        private float _idleTimer = 0f;
        private float _moveCooldown = 0f;
        private readonly Random _random = new Random();

        public override NodeStatus Execute(AIContext context)
        {
            // Idle for a bit
            if (_idleTimer > 0f)
            {
                _idleTimer -= TickSeconds;
                return NodeStatus.Running;
            }

            // Wait for the previous step's animation to finish
            if (_moveCooldown > 0f)
            {
                _moveCooldown -= TickSeconds;
                return NodeStatus.Running;
            }

            // Pick a walkable random target near spawn
            if (_wanderTarget == null)
            {
                _wanderTarget = PickWanderTarget(context);
                if (_wanderTarget == null)
                {
                    // Nothing walkable nearby (e.g. spawned off the map) - stay put
                    _idleTimer = 3f;
                    return NodeStatus.Running;
                }
            }

            // Reached target? Idle for a bit
            if (context.CurrentPosition.X == _wanderTarget.X &&
                context.CurrentPosition.Y == _wanderTarget.Y)
            {
                _wanderTarget = null;
                _idleTimer = _random.Next(2, 5); // 2-5 seconds
                return NodeStatus.Running;
            }

            // Move one step
            if (!MoveToward(context, _wanderTarget))
            {
                // Blocked both ways - pick a new target after a short pause
                _wanderTarget = null;
                _idleTimer = 1f;
            }

            return NodeStatus.Running;
        }

        /// <summary>
        /// Try a few random tiles around spawn and return the first walkable one (or null).
        /// </summary>
        private TilePosition PickWanderTarget(AIContext context)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                int dx = _random.Next(-MaxWanderDistance, MaxWanderDistance + 1);
                int dy = _random.Next(-MaxWanderDistance, MaxWanderDistance + 1);

                var candidate = new TilePosition(
                    context.SpawnPosition.X + dx,
                    context.SpawnPosition.Y + dy
                );

                if (AIMove.IsWalkable(context, candidate))
                    return candidate;
            }

            return null;
        }

        /// <summary>
        /// One step toward the target: try the longer axis first, then the other.
        /// Returns false if both are blocked.
        /// </summary>
        private bool MoveToward(AIContext context, TilePosition target)
        {
            int dx = Math.Sign(target.X - context.CurrentPosition.X);
            int dy = Math.Sign(target.Y - context.CurrentPosition.Y);

            bool xFirst = Math.Abs(target.X - context.CurrentPosition.X) >=
                          Math.Abs(target.Y - context.CurrentPosition.Y);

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
            _wanderTarget = null;
            _idleTimer = 0f;
            _moveCooldown = 0f;
        }
    }
}