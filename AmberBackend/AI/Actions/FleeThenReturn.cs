using AmberBackend.Movement;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AmberBackend.AI.Actions
{
    /// <summary>
    /// Run a short distance away from the target, wander there for a while, then go back to fighting.
    /// Happens once per fight; ResetCombat allows it again.
    /// </summary>
    public class FleeThenReturn : BehaviorNode
    {
        private const int FleeDistance = 6;        // tiles
        private const float WanderSeconds = 10f;
        private const int WanderRadius = 2;        // tiles around where it stopped running

        private readonly Random _random = new Random();
        private List<TilePosition> _path;          // null = hasn't started running
        private TilePosition _wanderCenter;        // null = still running
        private float _wanderUntil;
        private float _pauseUntil;

        public override NodeStatus Execute(AIContext context)
        {
            if (context.HasFled || context.FleeSpeed <= 0f)
                return NodeStatus.Failure;

            // Wait for the previous step's animation to finish
            if (!context.StepTimer.IsReady)
                return NodeStatus.Running;

            if (_wanderCenter == null)
            {
                if (_path == null)
                {
                    _path = FindEscapePath(context);
                    Console.WriteLine($"[AI:{context.EntityId}] Low health, running from {context.TargetPlayerId}");
                }

                if (RunOneStep(context))
                    return NodeStatus.Running;

                _wanderCenter = context.CurrentPosition;
                _wanderUntil = context.CurrentTime + WanderSeconds;
            }

            if (context.CurrentTime >= _wanderUntil)
            {
                context.HasFled = true;
                Console.WriteLine($"[AI:{context.EntityId}] Done fleeing, back to the fight");
                return NodeStatus.Success;
            }

            Wander(context);
            return NodeStatus.Running;
        }

        /// <summary>Returns false when there is nowhere further to run.</summary>
        private bool RunOneStep(AIContext context)
        {
            if (_path.Count == 0)
                return false;

            var next = _path[0];
            _path.RemoveAt(0);
            return AIMove.TryStep(context, next, 1f / context.FleeSpeed);
        }

        /// <summary>
        /// Steps to the tile furthest from the target, out of those within FleeDistance steps.
        /// Empty if the current tile is the furthest.
        /// </summary>
        private List<TilePosition> FindEscapePath(AIContext context)
        {
            var start = context.CurrentPosition;
            var cameFrom = new Dictionary<TilePosition, TilePosition> { [start] = null };
            var edge = new List<TilePosition> { start };

            for (int step = 0; step < FleeDistance; step++)
            {
                var nextEdge = new List<TilePosition>();
                foreach (var tile in edge)
                {
                    foreach (var neighbor in Neighbors(tile))
                    {
                        if (cameFrom.ContainsKey(neighbor) || !AIMove.IsWalkable(context, neighbor))
                            continue;
                        cameFrom[neighbor] = tile;
                        nextEdge.Add(neighbor);
                    }
                }
                edge = nextEdge;
            }

            var furthest = cameFrom.Keys
                .OrderByDescending(tile => Distance(tile, context.TargetPosition))
                .ThenBy(_ => _random.Next())
                .First();

            var path = new List<TilePosition>();
            for (var tile = furthest; tile != start; tile = cameFrom[tile])
                path.Add(tile);
            path.Reverse();
            return path;
        }

        private void Wander(AIContext context)
        {
            if (context.PatrolSpeed <= 0f || context.CurrentTime < _pauseUntil)
                return;

            var options = Neighbors(context.CurrentPosition)
                .Where(tile => Distance(tile, _wanderCenter) <= WanderRadius && AIMove.IsWalkable(context, tile))
                .ToList();

            if (options.Count > 0)
                AIMove.TryStep(context, options[_random.Next(options.Count)], 1f / context.PatrolSpeed);

            // Stop for a moment after some of the steps
            if (_random.Next(3) == 0)
                _pauseUntil = context.CurrentTime + 1f + (float)_random.NextDouble();
        }

        private static IEnumerable<TilePosition> Neighbors(TilePosition tile)
        {
            yield return new TilePosition(tile.X + 1, tile.Y);
            yield return new TilePosition(tile.X - 1, tile.Y);
            yield return new TilePosition(tile.X, tile.Y + 1);
            yield return new TilePosition(tile.X, tile.Y - 1);
        }

        private static int Distance(TilePosition a, TilePosition b)
        {
            return Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
        }

        public override void Reset()
        {
            _path = null;
            _wanderCenter = null;
            _pauseUntil = 0f;
        }
    }
}
