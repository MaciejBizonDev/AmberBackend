using AmberBackend.Database;
using AmberBackend.Movement;
using System;
using System.Collections.Generic;

namespace AmberBackend.Zones
{
    /// <summary>
    /// Manages all active zones.
    /// Creates, destroys, and routes to zones.
    /// </summary>
    public class ZoneManager
    {
        private readonly Dictionary<string, Zone> _zones = new Dictionary<string, Zone>();
        private readonly TilemapRepository _tilemaps;
        private readonly GridAStarPathfinder _pathfinder;
        private readonly EnemyRepository _enemyRepository;
        private readonly Dictionary<string, EnemyTemplate> _enemyTemplates;
        private WebSocketServer _webSocketServer;
        private readonly ZoneRepository _zoneRepository;
        public const int ZONE_SIZE = 100;
        private readonly AmberBackend.Spatial.SpatialGrid _spatialGrid;
        public enum GridDirection { North, South, East, West }
        private readonly Dictionary<(int x, int y), string> _worldGrid = new();
        private readonly Dictionary<string, (int x, int y)> _zoneGridPositions = new();


        public ZoneManager(TilemapRepository tilemaps, GridAStarPathfinder pathfinder, EnemyRepository enemyRepository, ZoneRepository zoneRepository, AmberBackend.Spatial.SpatialGrid spatialGrid)
        {
            _tilemaps = tilemaps;
            _pathfinder = pathfinder;
            _enemyRepository = enemyRepository;
            _zoneRepository = zoneRepository;
            _enemyTemplates = enemyRepository.LoadTemplates();
            _spatialGrid = spatialGrid;
        }

        // Set the WebSocketServer after construction
        public void SetWebSocketServer(WebSocketServer webSocketServer)
        {
            _webSocketServer = webSocketServer;
        }

        public Zone CreateZone(ZoneDefinition definition)
        {
            if (_zones.ContainsKey(definition.ZoneId))
            {
                Console.WriteLine($"[ZoneManager] Zone {definition.ZoneId} already exists");
                return _zones[definition.ZoneId];
            }
            if (_webSocketServer == null)
            {
                throw new InvalidOperationException("WebSocketServer must be set before creating zones");
            }

            // World zones share the overworld spatial grid.
            // Instances (caves, interiors, town_1) get their own isolated grid,
            // so their entities never appear in overworld proximity queries.
            bool isWorldZone = definition.ZoneType == "world";
            var gridForZone = isWorldZone
                ? _spatialGrid
                : new AmberBackend.Spatial.SpatialGrid();

            var zone = new Zone(definition, _tilemaps, _pathfinder, gridForZone);
            zone.SetBroadcaster(_webSocketServer);

            // Load enemy spawns from DB for this zone
            var enemySpawns = _enemyRepository.LoadSpawnsForZone(definition.ZoneId, _enemyTemplates);
            zone.LoadEnemySpawns(enemySpawns);

            var npcs = _zoneRepository.LoadNpcsForZone(definition.ZoneId);
            zone.LoadNpcSpawns(npcs);

            var portals = _zoneRepository.LoadPortalsForZone(definition.ZoneId);
            foreach (var portal in portals)
            {
                zone.AddPortal(portal);
            }

            _zones[definition.ZoneId] = zone;
            zone.Start();
            Console.WriteLine($"[ZoneManager] Created zone: {definition.ZoneId} ({(isWorldZone ? "overworld grid" : "isolated instance grid")})");

            if (isWorldZone && definition.WorldGridX.HasValue && definition.WorldGridY.HasValue)
            {
                var pos = (definition.WorldGridX.Value, definition.WorldGridY.Value);
                _worldGrid[pos] = definition.ZoneId;
                _zoneGridPositions[definition.ZoneId] = pos;
                Console.WriteLine($"[ZoneManager] Registered {definition.ZoneId} at world grid ({pos.Item1},{pos.Item2})");
            }
            return zone;
        }

        /// <summary>
        /// Get the zone adjacent to the given zone in a direction (null if none / not a world zone).
        /// </summary>
        public string GetNeighbor(string zoneId, GridDirection direction)
        {
            if (!_zoneGridPositions.TryGetValue(zoneId, out var pos))
                return null; // not a world zone or unknown

            var neighborPos = direction switch
            {
                GridDirection.North => (pos.x, pos.y + 1),
                GridDirection.South => (pos.x, pos.y - 1),
                GridDirection.East => (pos.x + 1, pos.y),
                GridDirection.West => (pos.x - 1, pos.y),
                _ => pos
            };

            return _worldGrid.TryGetValue(neighborPos, out var neighborId) ? neighborId : null;
        }

        /// <summary>
        /// Get a world zone's grid position (null if not a world zone).
        /// </summary>
        public (int x, int y)? GetGridPosition(string zoneId)
        {
            return _zoneGridPositions.TryGetValue(zoneId, out var pos) ? pos : null;
        }

        /// <summary>
        /// Given a position outside the current zone, find which adjacent world zone contains it.
        /// Returns (zoneId, position) or null if no adjacent zone contains it.
        /// Uses continuous coordinates - the position carries over directly.
        /// </summary>
        public string FindAdjacentZoneContaining(string currentZoneId, TilePosition pos)
        {
            // Only world zones participate in edge-crossing
            if (!_zoneGridPositions.ContainsKey(currentZoneId))
                return null;

            // Check all 4 cardinal neighbors
            foreach (GridDirection dir in System.Enum.GetValues(typeof(GridDirection)))
            {
                var neighborId = GetNeighbor(currentZoneId, dir);
                if (neighborId == null) continue;

                var neighbor = GetZone(neighborId);
                if (neighbor == null) continue;

                // Does the neighbor's bounds contain this position? (continuous coords)
                if (pos.X >= neighbor.MinX && pos.X <= neighbor.MaxX &&
                    pos.Y >= neighbor.MinY && pos.Y <= neighbor.MaxY)
                {
                    return neighborId;
                }
            }

            return null;
        }

        public enum GridDirection8 { N, NE, E, SE, S, SW, W, NW }

        /// <summary>
        /// Get all 8 surrounding world zones (null entries where no zone exists).
        /// </summary>
        public Dictionary<GridDirection8, string> GetAllNeighbors(string zoneId)
        {
            var result = new Dictionary<GridDirection8, string>();
            if (!_zoneGridPositions.TryGetValue(zoneId, out var pos))
                return result;

            var offsets = new Dictionary<GridDirection8, (int dx, int dy)>
            {
                { GridDirection8.N,  (0, 1) },
                { GridDirection8.NE, (1, 1) },
                { GridDirection8.E,  (1, 0) },
                { GridDirection8.SE, (1, -1) },
                { GridDirection8.S,  (0, -1) },
                { GridDirection8.SW, (-1, -1) },
                { GridDirection8.W,  (-1, 0) },
                { GridDirection8.NW, (-1, 1) },
            };

            foreach (var kvp in offsets)
            {
                var neighborPos = (pos.x + kvp.Value.dx, pos.y + kvp.Value.dy);
                if (_worldGrid.TryGetValue(neighborPos, out var neighborId))
                {
                    result[kvp.Key] = neighborId;
                }
            }

            return result;
        }

        /// <summary>
        /// Build the neighbor-zones payload for a player entering a zone.
        /// Each neighbor includes its bounds + walkable tiles.
        /// </summary>
        public List<object> BuildNeighborData(string zoneId)
        {
            var neighbors = GetAllNeighbors(zoneId);
            var payload = new List<object>();

            foreach (var kvp in neighbors)
            {
                var neighborId = kvp.Value;
                var neighborZone = GetZone(neighborId);
                if (neighborZone == null) continue;

                var walkData = neighborZone.MovementService.GetWalkabilityData();

                payload.Add(new
                {
                    zoneId = neighborId,
                    direction = kvp.Key.ToString(),
                    minX = walkData.MinX,
                    minY = walkData.MinY,
                    maxX = walkData.MaxX,
                    maxY = walkData.MaxY,
                    walkableTiles = walkData.WalkableTiles.Select(t => new { x = t.X, y = t.Y })
                });
            }

            return payload;
        }

        public Zone GetZone(string zoneId)
        {
            return _zones.TryGetValue(zoneId, out var zone) ? zone : null;
        }

        public IEnumerable<Zone> GetAllZones()
        {
            return _zones.Values;
        }

        public void DestroyZone(string zoneId)
        {
            if (!_zones.TryGetValue(zoneId, out var zone))
            {
                Console.WriteLine($"[ZoneManager] Zone {zoneId} doesn't exist");
                return;
            }
            zone.Stop();
            _zones.Remove(zoneId);
            Console.WriteLine($"[ZoneManager] Destroyed zone: {zoneId}");
        }

        public void StopAll()
        {
            foreach (var zone in _zones.Values)
            {
                zone.Stop();
            }
            _zones.Clear();
        }
    }
}