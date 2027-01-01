using AmberBackend.Movement;

namespace AmberBackend.AI.Actions
{
    /// <summary>
    /// The one way AI behaviors should move: asks MovementService (which refuses unwalkable tiles)
    /// and only updates the AI's own position if the move was accepted.
    /// Check context.StepTimer.IsReady before calling TryStep.
    /// </summary>
    public static class AIMove
    {
        public static bool TryStep(AIContext context, TilePosition to, float duration)
        {
            bool moved = context.MovementService.BroadcastNpcMovement(
                context.EntityId,
                context.CurrentPosition,
                to,
                duration);

            if (moved)
            {
                context.CurrentPosition = to;
                context.StepTimer.Start(duration);
            }

            return moved;
        }

        // Enough to walk around obstacles within chase range. Without a limit, looking for a
        // player who can't be reached would search the whole zone.
        private const int MinChaseSearchTiles = 1000;

        /// <summary>Path from the entity to a target it wants to fight. Empty if it can't be reached.</summary>
        public static System.Collections.Generic.List<TilePosition> FindChasePath(AIContext context, TilePosition target)
        {
            int chaseAreaSide = 2 * context.ChaseRange + 1;
            return context.Pathfinder.FindPath(
                context.CurrentPosition, target, context.MovementService.GetWalkability(),
                System.Math.Max(MinChaseSearchTiles, chaseAreaSide * chaseAreaSide));
        }

        public static bool IsWalkable(AIContext context, TilePosition pos)
        {
            return context.MovementService.GetWalkability().IsWalkable(pos);
        }
    }
}