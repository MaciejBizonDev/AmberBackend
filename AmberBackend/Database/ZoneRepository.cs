using AmberBackend.Movement;
using AmberBackend.Zones;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace AmberBackend.Database
{
    /// <summary>
    /// Loads zone definitions, NPCs, portals, and respawn points from the database.
    /// </summary>
    public class ZoneRepository
    {
        private readonly string _connectionString;

        public ZoneRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        // ============================================================
        // ZONES
        // ============================================================


        // ============================================================
        // NPCs
        // ============================================================

        public List<NpcSpawnPoint> LoadNpcsForZone(string zoneId)
        {
            var npcs = new List<NpcSpawnPoint>();

            using var conn = new NpgsqlConnection(_connectionString);
            conn.Open();

            using var cmd = new NpgsqlCommand(
                "SELECT spawn_id, npc_id, role, x, y, patrol_path, speed, patrol_speed, hp_regen, mana_regen FROM zone_npc_spawns WHERE zone_id = @zoneId",
                conn);
            cmd.Parameters.AddWithValue("zoneId", zoneId);
            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                var roleStr = reader.GetString(2);
                var role = Enum.TryParse<NpcRole>(roleStr, out var parsedRole)
                    ? parsedRole
                    : NpcRole.Neutral;

                var patrolJson = reader.IsDBNull(5) ? "[]" : reader.GetString(5);

                npcs.Add(new NpcSpawnPoint
                {
                    SpawnId = reader.GetString(0),
                    NpcId = reader.GetString(1),
                    Role = role,
                    SpawnPosition = new TilePosition(reader.GetInt32(3), reader.GetInt32(4)),
                    PatrolPath = ParseTilePositions(patrolJson),
                    Speed = reader.GetFloat(6),
                    PatrolSpeed = reader.IsDBNull(7) ? null : reader.GetFloat(7),
                    HpRegen = reader.GetFloat(8),
                    ManaRegen = reader.GetFloat(9)
                });
            }

            Console.WriteLine($"[ZoneRepository] Loaded {npcs.Count} NPCs for zone {zoneId}");
            return npcs;
        }

        // ============================================================
        // PORTALS
        // ============================================================

        public List<ZonePortal> LoadPortalsForZone(string zoneId)
        {
            var portals = new List<ZonePortal>();

            using var conn = new NpgsqlConnection(_connectionString);
            conn.Open();

            using var cmd = new NpgsqlCommand(
                "SELECT portal_id, zone_id, x, y, dest_zone_id, dest_x, dest_y FROM zone_portals WHERE zone_id = @zoneId",
                conn);
            cmd.Parameters.AddWithValue("zoneId", zoneId);
            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                portals.Add(new ZonePortal
                {
                    PortalId = reader.GetString(0),
                    SourceZoneId = reader.GetString(1),
                    TriggerPosition = new TilePosition(reader.GetInt32(2), reader.GetInt32(3)),
                    DestinationZoneId = reader.GetString(4),
                    DestinationPosition = new TilePosition(reader.GetInt32(5), reader.GetInt32(6))
                });
            }

            Console.WriteLine($"[ZoneRepository] Loaded {portals.Count} portals for zone {zoneId}");
            return portals;
        }

        // ============================================================
        // RESPAWN POINTS
        // ============================================================

        public List<TilePosition> LoadRespawnPointsForZone(string zoneId)
        {
            var points = new List<TilePosition>();

            using var conn = new NpgsqlConnection(_connectionString);
            conn.Open();

            using var cmd = new NpgsqlCommand(
                "SELECT x, y FROM zone_respawn_points WHERE zone_id = @zoneId ORDER BY id",
                conn);
            cmd.Parameters.AddWithValue("zoneId", zoneId);
            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                points.Add(new TilePosition(reader.GetInt32(0), reader.GetInt32(1)));
            }

            Console.WriteLine($"[ZoneRepository] Loaded {points.Count} respawn points for zone {zoneId}");
            return points;
        }

        // ============================================================
        // HELPERS
        // ============================================================

        private List<TilePosition> ParseTilePositions(string json)
        {
            var list = new List<TilePosition>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var element in doc.RootElement.EnumerateArray())
                {
                    int x = element.GetProperty("x").GetInt32();
                    int y = element.GetProperty("y").GetInt32();
                    list.Add(new TilePosition(x, y));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ZoneRepository] Failed to parse tile positions: {ex.Message}");
            }
            return list;
        }

        public List<ZoneDefinition> LoadAllZones()
        {
            var zones = new List<ZoneDefinition>();

            using var conn = new NpgsqlConnection(_connectionString);
            conn.Open();

            using var cmd = new NpgsqlCommand(
                "SELECT zone_id, display_name, tilemap_path, min_x, min_y, max_x, max_y, obstacle_tiles, zone_type, world_grid_x, world_grid_y FROM zones",
                conn);
            using var reader = cmd.ExecuteReader();

            while (reader.Read())
            {
                var obstacleJson = reader.IsDBNull(7) ? "[]" : reader.GetString(7);

                zones.Add(new ZoneDefinition
                {
                    ZoneId = reader.GetString(0),
                    Name = reader.GetString(1),
                    TilemapPath = reader.GetString(2),
                    MinX = reader.GetInt32(3),
                    MinY = reader.GetInt32(4),
                    MaxX = reader.GetInt32(5),
                    MaxY = reader.GetInt32(6),
                    ObstacleTiles = ParseObstacles(obstacleJson),
                    ZoneType = reader.IsDBNull(8) ? "world" : reader.GetString(8),
                    WorldGridX = reader.IsDBNull(9) ? (int?)null : reader.GetInt32(9),
                    WorldGridY = reader.IsDBNull(10) ? (int?)null : reader.GetInt32(10)
                });
            }

            Console.WriteLine($"[ZoneRepository] Loaded {zones.Count} zones");
            return zones;
        }

        private List<(int x, int y)> ParseObstacles(string json)
        {
            var list = new List<(int x, int y)>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var element in doc.RootElement.EnumerateArray())
                {
                    int x = element.GetProperty("x").GetInt32();
                    int y = element.GetProperty("y").GetInt32();
                    list.Add((x, y));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ZoneRepository] Failed to parse obstacles: {ex.Message}");
            }
            return list;
        }
    }
}