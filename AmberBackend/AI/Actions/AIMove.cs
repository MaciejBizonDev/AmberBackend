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

        public static bool IsWalkable(AIContext context, TilePosition pos)
        {
            return context.MovementService.GetWalkability().IsWalkable(pos);
        }
    }
}