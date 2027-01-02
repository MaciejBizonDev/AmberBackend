using AmberBackend.Movement;
using System.Collections.Generic;
using System.Linq;

namespace AmberBackend.Zones
{
    /// <summary>
    /// One rectangular painted region (bounds + its obstacle tiles).
    /// A region with all-zero (or inverted) bounds counts as "not painted yet".
    /// </summary>
    public class WalkRegion
    {
        public int MinX { get; }
        public int MinY { get; }
        public int MaxX { get; }
        public int MaxY { get; }
        public List<(int x, int y)> Obstacles { get; }

        public WalkRegion(int minX, int minY, int maxX, int maxY, IEnumerable<(int x, int y)> obstacles)
        {
            MinX = minX;
            MinY = minY;
            MaxX = maxX;
            MaxY = maxY;
            Obstacles = obstacles?.ToList() ?? new List<(int x, int y)>();
        }

        public bool HasBounds =>
            !(MinX == 0 && MinY == 0 && MaxX == 0 && MaxY == 0) && MaxX >= MinX && MaxY >= MinY;

        public bool Contains(int x, int y) =>
            x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
    }

    /// <summary>
    /// Walkability for a zone made of one or more painted regions.
    /// Walkable = inside ANY region's bounds AND not an obstacle.
    ///
    /// - Instances (town_1, caves) use a single region.
    /// - The overworld is the union of every world region (test_zone, west_zone, ...),
    ///   so walking between regions is just a normal step - no borders.
    /// - If no region has bounds yet, everything is walkable (fallback for unpainted zones).
    /// </summary>
    public class ZoneWalkability
    {
        // Bounding box of all painted regions (0s if none)
        public int MinX { get; }
        public int MinY { get; }
        public int MaxX { get; }
        public int MaxY { get; }

        private readonly List<WalkRegion> _regions = new List<WalkRegion>();
        private readonly HashSet<(int x, int y)> _obstacles = new HashSet<(int x, int y)>();

        /// <summary>Single-region constructor (instances, legacy callers).</summary>
        public ZoneWalkability(int minX, int minY, int maxX, int maxY, IEnumerable<(int x, int y)> obstacles)
            : this(new[] { new WalkRegion(minX, minY, maxX, maxY, obstacles) })
        {
        }

        /// <summary>Multi-region constructor (the overworld).</summary>
        public ZoneWalkability(IEnumerable<WalkRegion> regions)
        {
            foreach (var region in regions ?? Enumerable.Empty<WalkRegion>())
            {
                foreach (var o in region.Obstacles)
                    _obstacles.Add(o);

                if (region.HasBounds)
                    _regions.Add(region);
            }

            if (_regions.Count > 0)
            {
                MinX = _regions.Min(r => r.MinX);
                MinY = _regions.Min(r => r.MinY);
                MaxX = _regions.Max(r => r.MaxX);
                MaxY = _regions.Max(r => r.MaxY);
            }
        }

        public bool HasBounds => _regions.Count > 0;

        public bool IsWalkable(TilePosition pos)
        {
            if (_obstacles.Contains((pos.X, pos.Y)))
                return false;

            // Nothing painted yet -> everything walkable
            if (_regions.Count == 0)
                return true;

            foreach (var region in _regions)
            {
                if (region.Contains(pos.X, pos.Y))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// True if no unwalkable tile lies on the straight line between two tiles.
        /// Gives the same answer in both directions.
        /// </summary>
        public bool HasLineOfSight(TilePosition a, TilePosition b)
        {
            // Always walk the line from the same end, rounding could differ otherwise
            if (a.X > b.X || (a.X == b.X && a.Y > b.Y))
                (a, b) = (b, a);

            int dx = b.X - a.X, dy = b.Y - a.Y;
            int steps = System.Math.Max(dx, System.Math.Abs(dy));
            for (int i = 1; i < steps; i++)
            {
                int x = a.X + (int)System.Math.Floor((double)dx * i / steps + 0.5);
                int y = a.Y + (int)System.Math.Floor((double)dy * i / steps + 0.5);
                if (!IsWalkable(new TilePosition(x, y)))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Walkable tiles to send to the client (all regions, minus obstacles).
        /// </summary>
        public WalkabilityData GetWalkabilityData()
        {
            var data = new WalkabilityData
            {
                MinX = MinX,
                MinY = MinY,
                MaxX = MaxX,
                MaxY = MaxY,
                WalkableTiles = new List<WalkableTile>()
            };

            if (_regions.Count == 0)
            {
                System.Console.WriteLine("[ZoneWalkability] No bounds set - sending empty walkable list (client treats all as walkable)");
                return data;
            }

            // HashSet guards against regions that overlap
            var added = new HashSet<(int x, int y)>();
            foreach (var region in _regions)
            {
                for (int x = region.MinX; x <= region.MaxX; x++)
                {
                    for (int y = region.MinY; y <= region.MaxY; y++)
                    {
                        if (_obstacles.Contains((x, y))) continue;
                        if (!added.Add((x, y))) continue;
                        data.WalkableTiles.Add(new WalkableTile { X = x, Y = y });
                    }
                }
            }

            System.Console.WriteLine($"[ZoneWalkability] Computed {data.WalkableTiles.Count} walkable tiles from {_regions.Count} region(s), {_obstacles.Count} obstacles");
            return data;
        }
    }
}