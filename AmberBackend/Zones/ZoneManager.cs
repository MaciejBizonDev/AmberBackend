using AmberBackend.Database;
using AmberBackend.Movement;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AmberBackend.Zones
{
    /// <summary>
    /// Manages all active zones.
    ///
    /// The OVERWORLD is a single Zone built from every world region (test_zone, west_zone, ...).
    /// Regions are authoring units (painted + exported separately) but share one set of
    /// services at runtime, so there are no borders between them.
    ///
    /// INSTANCES (town_1, caves, interiors) are separate Zones with their own isolated grid,
    /// reached through portals.
    /// </summary>
    public class ZoneManager
    {
        public const string OVERWORLD_ID = "overworld";
        public const int ZONE_SIZE = 100;

        private readonly Dictionary<string, Zone> _zones = new Dictionary<string, Zone>();
        private readonly TilemapRepository _tilemaps;
        private readonly GridAStarPathfinder _pathfinder;
        private readonly EnemyRepository _enemyRepository;
        private readonly Dictionary<string, EnemyTemplate> _enemyTemplates;
        private WebSocketServer _webSocketServer;
        private readonly ZoneRepository _zoneRepository;
        private readonly AmberBackend.Spatial.SpatialGrid _spatialGrid;

        // Region id (e.g. "test_zone") -> canonical zone id ("overworld")
        private readonly Dictionary<string, string> _regionToZone = new Dictionary<string, string>();

        // World grid layout of regions (kept for authoring tools / terrain streaming later)
        public enum GridDirection { North, South, East, West }
        public enum GridDirection8 { N, NE, E, SE, S, SW, W, NW }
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

        // ============================================================
        // OVERWORLD
        // ============================================================

        /// <summary>
        /// Build the single overworld Zone from all world regions.
        /// Merges their walkability, enemies, NPCs and portals into one set of services.
        /// </summary>
        public Zone CreateOverworld(List<ZoneDefinition> regions)
        {
            if (regions == null || regions.Count == 0)
            {
                Console.WriteLine("[ZoneManager] No world regions found - overworld not created");
                return null;
            }
            if (_webSocketServer == null)
            {
                throw new InvalidOperationException("WebSocketServer must be set before creating zones");
            }

            var definition = new ZoneDefinition
            {
                ZoneId = OVERWORLD_ID,
                Name = "Overworld",
                TilemapPath = regions[0].TilemapPath,
                ZoneType = "world",
                Regions = regions,
                // Bounding box of all regions (walkability itself uses the exact regions)
                MinX = regions.Min(r => r.MinX),
                MinY = regions.Min(r => r.MinY),
                MaxX = regions.Max(r => r.MaxX),
                MaxY = regions.Max(r => r.MaxY)
            };

            var zone = new Zone(definition, _tilemaps, _pathfinder, _spatialGrid);
            zone.SetBroadcaster(_webSocketServer);

            // Merge every region's content into the one overworld zone
            var allEnemies = regions
                .SelectMany(r => _enemyRepository.LoadSpawnsForZone(r.ZoneId, _enemyTemplates))
                .ToList();
            var allNpcs = regions
                .SelectMany(r => _zoneRepository.LoadNpcsForZone(r.ZoneId))
                .ToList();

            zone.LoadEnemySpawns(allEnemies);
            zone.LoadNpcSpawns(allNpcs);

            foreach (var region in regions)
            {
                foreach (var portal in _zoneRepository.LoadPortalsForZone(region.ZoneId))
                {
                    zone.AddPortal(portal);
                }

                // Old ids keep working: GetZone("test_zone") -> overworld
                _regionToZone[region.ZoneId] = OVERWORLD_ID;

                if (region.WorldGridX.HasValue && region.WorldGridY.HasValue)
                {
                    var pos = (region.WorldGridX.Value, region.WorldGridY.Value);
                    _worldGrid[pos] = region.ZoneId;
                    _zoneGridPositions[region.ZoneId] = pos;
                }
            }

            _zones[OVERWORLD_ID] = zone;
            zone.Start();

            Console.WriteLine($"[ZoneManager] Created overworld from {regions.Count} region(s): {string.Join(", ", regions.Select(r => r.ZoneId))} | bounds ({definition.MinX},{definition.MinY})-({definition.MaxX},{definition.MaxY}) | {allEnemies.Count} enemies, {allNpcs.Count} NPCs");
            return zone;
        }

        // ============================================================
        // INSTANCES
        // ============================================================

        /// <summary>
        /// Create an instance zone (town_1, caves, interiors).
        /// Each instance gets its own isolated spatial grid, so its entities never
        /// appear in overworld proximity queries.
        /// </summary>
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

            var zone = new Zone(definition, _tilemaps, _pathfinder, new AmberBackend.Spatial.SpatialGrid());
            zone.SetBroadcaster(_webSocketServer);

            var enemySpawns = _enemyRepository.LoadSpawnsForZone(definition.ZoneId, _enemyTemplates);
            zone.LoadEnemySpawns(enemySpawns);

            var npcs = _zoneRepository.LoadNpcsForZone(definition.ZoneId);
            zone.LoadNpcSpawns(npcs);

            foreach (var portal in _zoneRepository.LoadPortalsForZone(definition.ZoneId))
            {
                zone.AddPortal(portal);
            }

            _zones[definition.ZoneId] = zone;
            zone.Start();
            Console.WriteLine($"[ZoneManager] Created instance zone: {definition.ZoneId} (isolated grid)");
            return zone;
        }

        // ============================================================
        // LOOKUP
        // ============================================================

        /// <summary>
        /// Get a zone by id. World region ids (test_zone, west_zone) resolve to the overworld.
        /// </summary>
        public Zone GetZone(string zoneId)
        {
            if (string.IsNullOrEmpty(zoneId))
                return null;

            if (_zones.TryGetValue(zoneId, out var zone))
                return zone;

            if (_regionToZone.TryGetValue(zoneId, out var canonicalId) &&
                _zones.TryGetValue(canonicalId, out zone))
                return zone;

            return null;
        }

        public IEnumerable<Zone> GetAllZones()
        {
            return _zones.Values;
        }

        // ============================================================
        // WORLD GRID (region layout - kept for tools / terrain streaming)
        // ============================================================

        public string GetNeighbor(string zoneId, GridDirection direction)
        {
            if (!_zoneGridPositions.TryGetValue(zoneId, out var pos))
                return null;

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

        public (int x, int y)? GetGridPosition(string zoneId)
        {
            return _zoneGridPositions.TryGetValue(zoneId, out var pos) ? pos : null;
        }

        /// <summary>
        /// Legacy edge-crossing between world zones. The overworld has no internal borders now,
        /// so this returns null for it (only regions are on the grid, and players are never in a region).
        /// </summary>
        public string FindAdjacentZoneContaining(string currentZoneId, TilePosition pos)
        {
            if (!_zoneGridPositions.ContainsKey(currentZoneId))
                return null;

            foreach (GridDirection dir in Enum.GetValues(typeof(GridDirection)))
            {
                var neighborId = GetNeighbor(currentZoneId, dir);
                if (neighborId == null) continue;

                var neighbor = GetZone(neighborId);
                if (neighbor == null) continue;

                if (pos.X >= neighbor.MinX && pos.X <= neighbor.MaxX &&
                    pos.Y >= neighbor.MinY && pos.Y <= neighbor.MaxY)
                {
                    return neighborId;
                }
            }

            return null;
        }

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
        /// Neighbor data for the legacy edge-crossing client flow.
        /// The overworld already sends walkability for ALL regions at login,
        /// so for the overworld this returns an empty list.
        /// </summary>
        public List<object> BuildNeighborData(string zoneId)
        {
            var neighbors = GetAllNeighbors(zoneId);
            var payload = new List<object>();

            foreach (var kvp in neighbors)
            {
                var neighborZone = GetZone(kvp.Value);
                if (neighborZone == null) continue;

                var walkData = neighborZone.MovementService.GetWalkabilityData();

                payload.Add(new
                {
                    zoneId = kvp.Value,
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

        // ============================================================
        // LIFECYCLE
        // ============================================================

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