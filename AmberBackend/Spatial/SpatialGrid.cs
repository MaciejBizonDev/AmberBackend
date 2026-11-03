using AmberBackend.Movement;
using System;
using System.Collections.Generic;

namespace AmberBackend.Spatial
{
    /// <summary>
    /// Spatial index for the continuous overworld. Divides space into fixed-size cells
    /// and tracks which entities occupy each cell, enabling fast "who is near (x,y)" queries.
    ///
    /// This is the foundation of Area-of-Interest (AoI): instead of broadcasting to a whole
    /// zone, we query the cells overlapping a position's AoI radius and act on just those entities.
    ///
    /// Phase 1: additive. Populated alongside existing zones; nothing depends on it yet.
    /// </summary>
    public class SpatialGrid
    {
        public const int CELL_SIZE = 32;   // tiles per cell (square)

        // cell (cx, cy) -> set of entity ids in that cell
        private readonly Dictionary<(int cx, int cy), HashSet<string>> _cells = new();

        // entity id -> its current cell (so we can move it between cells efficiently)
        private readonly Dictionary<string, (int cx, int cy)> _entityCell = new();

        // entity id -> its current tile position (kept in sync so queries can range-filter precisely)
        private readonly Dictionary<string, TilePosition> _entityPos = new();

        // ---- cell math ----

        public static (int cx, int cy) CellOf(int x, int y)
        {
            // Floor division so negative coords bucket correctly
            int cx = (int)Math.Floor(x / (double)CELL_SIZE);
            int cy = (int)Math.Floor(y / (double)CELL_SIZE);
            return (cx, cy);
        }

        public static (int cx, int cy) CellOf(TilePosition pos) => CellOf(pos.X, pos.Y);

        // ---- entity lifecycle ----

        /// <summary>Add or move an entity to the cell matching its position.</summary>
        public void UpdateEntity(string entityId, TilePosition pos)
        {
            var newCell = CellOf(pos);
            _entityPos[entityId] = pos;

            if (_entityCell.TryGetValue(entityId, out var oldCell))
            {
                if (oldCell == newCell)
                    return; // same cell, nothing to move

                // remove from old cell
                if (_cells.TryGetValue(oldCell, out var oldSet))
                {
                    oldSet.Remove(entityId);
                    if (oldSet.Count == 0) _cells.Remove(oldCell);
                }
            }

            // add to new cell
            if (!_cells.TryGetValue(newCell, out var set))
            {
                set = new HashSet<string>();
                _cells[newCell] = set;
            }
            set.Add(entityId);
            _entityCell[entityId] = newCell;
        }

        /// <summary>Remove an entity from the grid entirely.</summary>
        public void RemoveEntity(string entityId)
        {
            if (_entityCell.TryGetValue(entityId, out var cell))
            {
                if (_cells.TryGetValue(cell, out var set))
                {
                    set.Remove(entityId);
                    if (set.Count == 0) _cells.Remove(cell);
                }
                _entityCell.Remove(entityId);
            }
            _entityPos.Remove(entityId);
        }

        // ---- queries ----

        /// <summary>
        /// All entity ids within `radius` tiles (Chebyshev/box) of the given position.
        /// Checks only the cells overlapping the radius, then range-filters by exact position.
        /// </summary>
        public List<string> QueryNearby(TilePosition center, int radius)
        {
            var result = new List<string>();

            // which cells does the box [center +/- radius] overlap?
            var (minCx, minCy) = CellOf(center.X - radius, center.Y - radius);
            var (maxCx, maxCy) = CellOf(center.X + radius, center.Y + radius);

            for (int cx = minCx; cx <= maxCx; cx++)
            {
                for (int cy = minCy; cy <= maxCy; cy++)
                {
                    if (!_cells.TryGetValue((cx, cy), out var set)) continue;
                    foreach (var id in set)
                    {
                        if (!_entityPos.TryGetValue(id, out var pos)) continue;
                        // precise box filter (cells on the edge may include out-of-range entities)
                        if (Math.Abs(pos.X - center.X) <= radius && Math.Abs(pos.Y - center.Y) <= radius)
                        {
                            result.Add(id);
                        }
                    }
                }
            }

            return result;
        }

        /// <summary>Current tracked position of an entity, or null.</summary>
        public TilePosition GetPosition(string entityId)
        {
            return _entityPos.TryGetValue(entityId, out var pos) ? pos : null;
        }

        /// <summary>Current cell of an entity (for debugging/inspection).</summary>
        public (int cx, int cy)? GetCell(string entityId)
        {
            return _entityCell.TryGetValue(entityId, out var cell) ? cell : null;
        }

        public int EntityCount => _entityPos.Count;
        public int CellCount => _cells.Count;
    }
}