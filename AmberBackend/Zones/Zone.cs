using AmberBackend.AI;
using AmberBackend.Combat;
using AmberBackend.Movement;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AmberBackend.Zones
{
    /// <summary>
    /// A game zone with its own services and entities.
    /// The overworld is one Zone built from all world regions; each instance is its own Zone.
    ///
    /// Interest management: each player only knows about entities within their area of interest.
    /// Entities entering range get an entity_spawned, entities leaving range get an entity_removed.
    /// </summary>
    public class Zone
    {
        public string ZoneId { get; }
        public string Name { get; }

        public int MinX { get; private set; }
        public int MinY { get; private set; }
        public int MaxX { get; private set; }
        public int MaxY { get; private set; }

        // Zone-specific services
        public MovementService MovementService { get; }
        public CombatService CombatService { get; }
        public NPCService NPCService { get; }
        public AIService AIService { get; private set; }

        private readonly NPCStateManager _npcStateManager = new NPCStateManager();

        // Entities in this zone
        private readonly HashSet<string> _playerIds = new HashSet<string>();
        private readonly Dictionary<string, EnemySpawnPoint> _enemySpawns = new Dictionary<string, EnemySpawnPoint>();
        private readonly List<ZonePortal> _portals = new List<ZonePortal>();
        private readonly HashSet<string> _aiEnabledNpcs = new HashSet<string>();

        // Interest management: playerId -> entity ids that player currently knows about
        private readonly Dictionary<string, HashSet<string>> _known = new Dictionary<string, HashSet<string>>();
        private readonly object _interestLock = new object();
        private int _interestCounter = 0;
        private const int INTEREST_EVERY_N_TICKS = 3; // 3 x 100ms = every 300ms

        private CancellationTokenSource _cts;
        private Task _npcUpdateTask;
        private Task _respawnTask;

        private WebSocketServer _webSocketServer;
        //private readonly TilemapRepository _tilemaps;
        private readonly GridAStarPathfinder _pathfinder;
        private readonly Dictionary<string, NpcSpawnPoint> _npcSpawns = new Dictionary<string, NpcSpawnPoint>();
        private int _statsBroadcastCounter = 0;

        public Zone(ZoneDefinition definition, GridAStarPathfinder pathfinder, AmberBackend.Spatial.SpatialGrid spatialGrid, IReadOnlyDictionary<string, AbilityDefinition> abilities)
        {
            ZoneId = definition.ZoneId;
            Name = definition.Name;
            MinX = definition.MinX;
            MinY = definition.MinY;
            MaxX = definition.MaxX;
            MaxY = definition.MaxY;

            
            _pathfinder = pathfinder;

            ZoneWalkability walkability;
            if (definition.Regions != null && definition.Regions.Count > 0)
            {
                // Overworld: union of all painted regions
                walkability = new ZoneWalkability(
                    definition.Regions.Select(r => new WalkRegion(r.MinX, r.MinY, r.MaxX, r.MaxY, r.ObstacleTiles))
                );
                Console.WriteLine($"[Zone:{ZoneId}] Built from {definition.Regions.Count} region(s), bounding box ({definition.MinX},{definition.MinY}) to ({definition.MaxX},{definition.MaxY})");
            }
            else
            {
                // Instance: single region
                walkability = new ZoneWalkability(
                    definition.MinX, definition.MinY,
                    definition.MaxX, definition.MaxY,
                    definition.ObstacleTiles
                );
                Console.WriteLine($"[Zone:{ZoneId}] Bounds from definition: ({definition.MinX},{definition.MinY}) to ({definition.MaxX},{definition.MaxY}), obstacles={definition.ObstacleTiles.Count}");
            }

            MovementService = new MovementService(walkability, spatialGrid);
            NPCService = new NPCService(MovementService.GetWalkability().IsWalkable);
            CombatService = new CombatService(MovementService, abilities);

            CombatService.OnAbilityResult += HandleAbilityResult;

            NPCService.OnNpcMove += (npcId, from, to, duration) =>
            {
                MovementService.BroadcastNpcMovement(npcId, from, to, duration);
            };

            Console.WriteLine($"[Zone:{ZoneId}] Zone created: {Name}");
        }

        /// <summary>
        /// Set the WebSocket broadcaster for this zone (called after construction).
        /// </summary>
        public void SetBroadcaster(WebSocketServer webSocketServer)
        {
            _webSocketServer = webSocketServer;
            MovementService.SetBroadcaster(webSocketServer, ZoneId);
            CombatService.SetBroadcaster(webSocketServer, ZoneId);

            // Create AIService now that we have WebSocketServer
            AIService = new AIService(
                MovementService,
                CombatService,
                _pathfinder,
                ZoneId,
                _npcStateManager,
                webSocketServer
            );
        }

        // ============================================================
        // PORTALS
        // ============================================================

        public void AddPortal(ZonePortal portal)
        {
            _portals.Add(portal);
            Console.WriteLine($"[Zone:{ZoneId}] Added portal {portal.PortalId} at ({portal.TriggerPosition.X}, {portal.TriggerPosition.Y}) -> {portal.DestinationZoneId}");
        }

        public ZonePortal CheckForPortal(TilePosition position)
        {
            foreach (var portal in _portals)
            {
                if (portal.TriggerPosition.X == position.X && portal.TriggerPosition.Y == position.Y)
                {
                    return portal;
                }
            }
            return null;
        }

        // ============================================================
        // SPAWNING
        // ============================================================

        public void LoadEnemySpawns(List<EnemySpawnPoint> spawns)
        {
            _enemySpawns.Clear();
            foreach (var spawn in spawns)
            {
                _enemySpawns[spawn.SpawnId] = spawn;
            }
            Console.WriteLine($"[Zone:{ZoneId}] Loaded {spawns.Count} enemy spawns from DB");
        }

        public void LoadNpcSpawns(List<NpcSpawnPoint> npcs)
        {
            _npcSpawns.Clear();
            foreach (var npc in npcs)
            {
                _npcSpawns[npc.SpawnId] = npc;
            }
            Console.WriteLine($"[Zone:{ZoneId}] Loaded {npcs.Count} NPC spawns from DB");
        }

        private void SpawnAllEnemies()
        {
            foreach (var spawn in _enemySpawns.Values)
            {
                SpawnEnemy(spawn);
            }
        }

        private void SpawnEnemy(EnemySpawnPoint spawn)
        {
            var template = spawn.Template;

            NPCService.SpawnNpc(spawn.EnemyId, spawn.SpawnPosition, spawn.PatrolPath, template.PatrolSpeed ?? template.Speed);
            MovementService.RegisterEntity(spawn.EnemyId, spawn.SpawnPosition, template.Speed);

            CombatService.RegisterEntity(spawn.EnemyId, new PlayerStats
            {
                PlayerId = spawn.EnemyId,
                Hp = template.MaxHp,
                MaxHp = template.MaxHp,
                Mana = 0,
                MaxMana = 0,
                Level = 1,
                AttackPower = template.AttackPower,
                Regen = new RegenRates(template.HpRegen, template.ManaRegen),
                IsAttackable = true,
                Team = Team.Enemy
            });

            if (template.AIBehavior != AIBehaviorType.Passive)
            {
                AIService.RegisterEnemy(spawn.EnemyId, spawn.SpawnPosition, template, spawn.PatrolPath);
                NPCService.DisableNpc(spawn.EnemyId);
            }

            spawn.IsAlive = true;
            Console.WriteLine($"[Zone:{ZoneId}] Spawned enemy: {spawn.EnemyId} ({template.DisplayName}) at ({spawn.SpawnPosition.X}, {spawn.SpawnPosition.Y}) with {template.MaxHp} HP");
        }

        private void SpawnAllNpcs()
        {
            foreach (var npc in _npcSpawns.Values)
            {
                SpawnNpc(npc);
            }
        }

        private void SpawnNpc(NpcSpawnPoint npc)
        {
            NPCService.SpawnNpc(npc.NpcId, npc.SpawnPosition, npc.PatrolPath, npc.PatrolSpeed ?? npc.Speed);
            MovementService.RegisterEntity(npc.NpcId, npc.SpawnPosition, npc.Speed);
            CombatService.RegisterEntity(npc.NpcId);

            var stats = CombatService.GetStats(npc.NpcId);
            if (stats != null)
            {
                stats.IsAttackable = false;
                stats.Regen = new RegenRates(npc.HpRegen, npc.ManaRegen);
            }

            Console.WriteLine($"[Zone:{ZoneId}] Spawned NPC: {npc.NpcId} ({npc.Role}) at ({npc.SpawnPosition.X}, {npc.SpawnPosition.Y})");
        }

        private void UpdateAIPlayerDetection()
        {
            foreach (var playerId in _playerIds.ToList())
            {
                var playerPos = MovementService.GetEntityPosition(playerId);
                if (playerPos != null)
                {
                    AIService.NotifyPlayerNearby(playerId, playerPos);
                }
            }
        }

        private void HandleAbilityResult(AbilityResultMessage result)
        {
            if (!result.wasKilled)
                return;

            var spawn = _enemySpawns.Values.FirstOrDefault(s => s.EnemyId == result.targetId);
            if (spawn == null)
                return;

            // Grab the position before removal, so we know who to tell
            var deathPos = MovementService.GetEntityPosition(spawn.EnemyId);

            AIService.UnregisterEnemy(spawn.EnemyId);
            MovementService.RemoveEntity(spawn.EnemyId);
            CombatService.RemoveEntity(spawn.EnemyId);

            spawn.IsAlive = false;
            spawn.DeathTime = DateTime.UtcNow;

            var respawnTime = spawn.Template?.RespawnTime ?? 10f;
            Console.WriteLine($"[Zone:{ZoneId}] Enemy {spawn.EnemyId} killed. Respawning in {respawnTime}s");

            MovementService.BroadcastAround(deathPos, new
            {
                type = "entity_died",
                playerId = spawn.EnemyId
            });
        }

        // ============================================================
        // UPDATE LOOP
        // ============================================================

        public void Start()
        {
            SpawnAllEnemies();
            SpawnAllNpcs();
            _cts = new CancellationTokenSource();
            _npcUpdateTask = Task.Run(async () =>
            {
                while (!_cts.Token.IsCancellationRequested)
                {
                    try
                    {
                        TickNonAINPCs();
                        UpdateAIPlayerDetection();
                        AIService.Tick(0.1f);
                        CombatService.TickAbilities();
                        CombatService.TickRegen(0.1f);
                        CheckRespawns();

                        // Interest management every 300ms
                        _interestCounter++;
                        if (_interestCounter >= INTEREST_EVERY_N_TICKS)
                        {
                            _interestCounter = 0;
                            UpdateInterest();
                        }

                        // Broadcast changing stats every 1 second (10 ticks x 100ms)
                        _statsBroadcastCounter++;
                        if (_statsBroadcastCounter >= 10)
                        {
                            _statsBroadcastCounter = 0;
                            BroadcastStats();
                        }

                        await Task.Delay(100, _cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Zone:{ZoneId}] Update loop error: {ex.Message}");
                    }
                }
            }, _cts.Token);

            Console.WriteLine($"[Zone:{ZoneId}] Started update loops");
        }

        private void TickNonAINPCs()
        {
            // TODO: NPCService needs a way to tick only specific NPCs
            // For now, this will tick all - AI movement will override
            NPCService.Tick();
        }

        /// <summary>
        /// Call this when walkability changes (door opens/closes, wall destroyed, etc.)
        /// </summary>
        public void BroadcastWalkabilityChange(int x, int y, bool walkable)
        {
            if (_webSocketServer == null)
            {
                Console.WriteLine($"[Zone:{ZoneId}] Cannot broadcast walkability - no WebSocketServer");
                return;
            }

            var message = new
            {
                type = "walkability_delta",
                changes = new[]
                {
                    new { x = x, y = y, walkable = walkable }
                }
            };

            _webSocketServer.BroadcastToZone(ZoneId, message);

            Console.WriteLine($"[Zone:{ZoneId}] Broadcast walkability change: ({x},{y}) = {walkable}");
        }

        private void CheckRespawns()
        {
            var now = DateTime.UtcNow;
            foreach (var spawn in _enemySpawns.Values)
            {
                if (spawn.IsAlive)
                    continue;

                var timeSinceDeath = (now - spawn.DeathTime).TotalSeconds;
                var respawnTime = spawn.Template?.RespawnTime ?? 10f;

                if (timeSinceDeath >= respawnTime)
                {
                    Console.WriteLine($"[Zone:{ZoneId}] Respawning {spawn.EnemyId}");
                    SpawnEnemy(spawn);
                    // No broadcast here: interest management sends entity_spawned
                    // to players who are actually in range.
                }
            }
        }

        public void Stop()
        {
            _cts?.Cancel();
            _npcUpdateTask?.Wait(1000);
            _respawnTask?.Wait(1000);
            Console.WriteLine($"[Zone:{ZoneId}] Stopped");
        }

        // ============================================================
        // INTEREST MANAGEMENT
        // ============================================================

        /// <summary>
        /// For every player, compare what they know about with what is actually nearby.
        /// New entities within ENTER radius get entity_spawned; known entities beyond
        /// LEAVE radius (or gone entirely) get entity_removed.
        /// </summary>
        private void UpdateInterest()
        {
            if (_webSocketServer == null) return;

            List<string> players;
            lock (_interestLock)
            {
                players = _playerIds.ToList();
            }

            foreach (var playerId in players)
            {
                var center = MovementService.GetEntityPosition(playerId);
                if (center == null) continue;

                var enterSet = MovementService.GetNearbyEntities(center, MovementService.AOI_ENTER_RADIUS);
                var leaveSet = MovementService.GetNearbyEntities(center, MovementService.AOI_RADIUS).ToHashSet();

                var toSpawn = new List<(string id, string type, TilePosition pos)>();
                var toRemove = new List<string>();

                lock (_interestLock)
                {
                    if (!_known.TryGetValue(playerId, out var known))
                    {
                        known = new HashSet<string>();
                        _known[playerId] = known;
                    }

                    foreach (var id in enterSet)
                    {
                        if (id == playerId || known.Contains(id)) continue;

                        var type = GetEntityType(id);
                        var pos = MovementService.GetEntityPosition(id);
                        if (type == null || pos == null) continue;

                        known.Add(id);
                        toSpawn.Add((id, type, pos));
                    }

                    foreach (var id in known.ToList())
                    {
                        if (!leaveSet.Contains(id))
                        {
                            known.Remove(id);
                            toRemove.Add(id);
                        }
                    }
                }

                // Send outside the lock
                foreach (var s in toSpawn)
                {
                    _ = _webSocketServer.SendToPlayer(playerId, new
                    {
                        type = "entity_spawned",
                        playerId = s.id,
                        x = s.pos.X,
                        y = s.pos.Y,
                        entityType = s.type
                    });
                }

                foreach (var id in toRemove)
                {
                    _ = _webSocketServer.SendToPlayer(playerId, new
                    {
                        type = "entity_removed",
                        playerId = id
                    });
                }
            }
        }

        /// <summary>
        /// "player", "enemy" (alive only), "npc", or null if the id isn't a visible entity here.
        /// </summary>
        private string GetEntityType(string entityId)
        {
            if (_playerIds.Contains(entityId))
                return "player";

            foreach (var spawn in _enemySpawns.Values)
            {
                if (spawn.EnemyId == entityId)
                    return spawn.IsAlive ? "enemy" : null;
            }

            foreach (var npc in _npcSpawns.Values)
            {
                if (npc.NpcId == entityId)
                    return "npc";
            }

            return null;
        }

        // ============================================================
        // PLAYERS
        // ============================================================

        public void AddPlayer(string playerId, TilePosition spawnPosition, RegenRates regen)
        {
            lock (_interestLock)
            {
                if (_playerIds.Contains(playerId))
                {
                    Console.WriteLine($"[Zone:{ZoneId}] Player {playerId} already in zone");
                    return;
                }
                _playerIds.Add(playerId);
                _known[playerId] = new HashSet<string>();
            }

            MovementService.RegisterEntity(playerId, spawnPosition, speed: 4f);
            CombatService.RegisterEntity(playerId, new PlayerStats { PlayerId = playerId, Regen = regen, Team = Team.Player });

            // No zone-wide entity_spawned anymore: other players nearby get it
            // from interest management on the next tick.
            Console.WriteLine($"[Zone:{ZoneId}] Player {playerId} entered. Total players: {_playerIds.Count}");
        }

        public void RemovePlayer(string playerId)
        {
            lock (_interestLock)
            {
                if (!_playerIds.Contains(playerId))
                {
                    Console.WriteLine($"[Zone:{ZoneId}] Player {playerId} not in zone");
                    return;
                }

                _playerIds.Remove(playerId);
                _known.Remove(playerId);

                // Forget this player in everyone else's view, so a quick re-login
                // gets a fresh entity_spawned instead of being invisible
                foreach (var known in _known.Values)
                {
                    known.Remove(playerId);
                }
            }

            MovementService.RemoveEntity(playerId);
            _npcStateManager.ClearPlayerStates(playerId);

            Console.WriteLine($"[Zone:{ZoneId}] Player {playerId} left. Total players: {_playerIds.Count}");
        }

        /// <summary>
        /// Snapshot of every visible entity in the zone (no interest filtering).
        /// </summary>
        public List<EntityStateDto> GetSnapshot()
        {
            var snapshot = MovementService.GetAllEntitiesSnapshot();

            var enemyIds = _enemySpawns.Values
                .Select(s => s.EnemyId)
                .ToHashSet();

            var aliveEnemyIds = _enemySpawns.Values
                .Where(s => s.IsAlive)
                .Select(s => s.EnemyId)
                .ToHashSet();

            var npcIds = _npcSpawns.Values
                .Select(s => s.NpcId)
                .ToHashSet();

            var filtered = snapshot.Where(e =>
                _playerIds.Contains(e.playerId) ||
                aliveEnemyIds.Contains(e.playerId) ||
                npcIds.Contains(e.playerId)
            ).ToList();

            foreach (var entity in filtered)
            {
                if (_playerIds.Contains(entity.playerId))
                    entity.entityType = "player";
                else if (enemyIds.Contains(entity.playerId))
                    entity.entityType = "enemy";
                else if (npcIds.Contains(entity.playerId))
                    entity.entityType = "npc";
                else
                    entity.entityType = "unknown";
            }

            return filtered;
        }

        /// <summary>
        /// Snapshot for one player: only entities within their area of interest
        /// (plus the player themselves). Also records them as "known" for that player.
        /// Use this for login and state_request instead of GetSnapshot().
        /// </summary>
        public List<EntityStateDto> GetSnapshotFor(string playerId)
        {
            var full = GetSnapshot();
            var center = MovementService.GetEntityPosition(playerId);
            if (center == null)
                return full;

            var nearby = MovementService.GetNearbyEntities(center, MovementService.AOI_ENTER_RADIUS).ToHashSet();
            var result = full.Where(e => e.playerId == playerId || nearby.Contains(e.playerId)).ToList();

            lock (_interestLock)
            {
                if (!_known.TryGetValue(playerId, out var known))
                {
                    known = new HashSet<string>();
                    _known[playerId] = known;
                }

                foreach (var e in result)
                {
                    if (e.playerId != playerId)
                        known.Add(e.playerId);
                }
            }

            return result;
        }

        public bool HasPlayer(string playerId)
        {
            return _playerIds.Contains(playerId);
        }

        public int PlayerCount => _playerIds.Count;

        /// <summary>
        /// Players that aren't at full health and mana, plus everything that regenerated since the
        /// last broadcast (which includes the moment it reached full).
        /// </summary>
        private void BroadcastStats()
        {
            if (_webSocketServer == null) return;

            var damagedPlayers = _playerIds.ToList().Where(id =>
                CombatService.GetStats(id) is { } s && (s.Hp < s.MaxHp || s.Mana < s.MaxMana));

            foreach (var entityId in CombatService.TakeRegenerated().Union(damagedPlayers))
            {
                var stats = CombatService.GetStats(entityId);
                if (stats == null) continue;

                MovementService.BroadcastAroundEntity(entityId, new
                {
                    type = "stats_update",
                    playerId = entityId,
                    hp = stats.Hp,
                    maxHp = stats.MaxHp,
                    mana = stats.Mana,
                    maxMana = stats.MaxMana,
                    level = stats.Level
                });
            }
        }
    }
}