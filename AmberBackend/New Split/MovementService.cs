using AmberBackend.Movement;
using AmberBackend.Spatial;
using AmberBackend.Zones;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.WebSockets;

public class MovementService
{
    private readonly AmberBackend.Zones.ZoneWalkability _walkability;
    private readonly Dictionary<string, EntityState> _entities = new();
    private WebSocketServer _webSocketServer;
    private string _zoneId;

    public event Action<string, TilePosition, TilePosition, float> OnEntityMove;
    public event Action<string, TilePosition, string> OnPositionCorrected;
    public event Action<string> OnEntityRemoved;
    private readonly Dictionary<string, Direction> _entityFacing = new();
    private readonly AmberBackend.Spatial.SpatialGrid _spatialGrid;
    public const int AOI_ENTER_RADIUS = 30;  // entities appear when they come this close
    public const int AOI_RADIUS = 34;        // entities disappear beyond this; also the broadcast radius
    public MovementService(AmberBackend.Zones.ZoneWalkability walkability, AmberBackend.Spatial.SpatialGrid spatialGrid)
    {
        _walkability = walkability;
        _spatialGrid = spatialGrid;
    }

    public void SetBroadcaster(WebSocketServer webSocketServer, string zoneId)
    {
        _webSocketServer = webSocketServer;
        _zoneId = zoneId;
    }

    public void RegisterEntity(string entityId, TilePosition position, float speed)
    {
        _entities[entityId] = new EntityState
        {
            EntityId = entityId,
            Position = position,
            Speed = speed,
            Status = "idle"
        };
        _entityFacing[entityId] = Direction.Down;
        _spatialGrid.UpdateEntity(entityId, position);
        Console.WriteLine($"[MovementService] Registered {entityId} at ({position.X}, {position.Y}) | grid: {_spatialGrid.EntityCount} entities");
    }

    public void RemoveEntity(string entityId)
    {
        if (_entities.Remove(entityId))
        {
            _entityFacing.Remove(entityId);
            _spatialGrid.RemoveEntity(entityId);
            Console.WriteLine($"[MovementService] Removed entity {entityId}");
            OnEntityRemoved?.Invoke(entityId);
        }
    }

    public TilePosition GetEntityPosition(string entityId)
    {
        return _entities.TryGetValue(entityId, out var state) ? state.Position : null;
    }

    public void OnPositionUpdate(string entityId, TilePosition newPosition)
    {
        if (!_entities.TryGetValue(entityId, out var state))
            return;

        if (!IsWalkable(newPosition))
        {
            Console.WriteLine($"[MovementService] Position correction: {entityId} tried to move to unwalkable {newPosition}");
            OnPositionCorrected?.Invoke(entityId, state.Position, "unwalkable_tile");

            if (_webSocketServer != null && !string.IsNullOrEmpty(_zoneId))
            {
                _webSocketServer.SendToPlayer(entityId, new
                {
                    type = "position_correction",
                    playerId = entityId,
                    x = state.Position.X,
                    y = state.Position.Y,
                    reason = "unwalkable_tile"
                });
            }
            return;
        }

        var fromPosition = state.Position;
        state.Position = newPosition;
        _spatialGrid.UpdateEntity(entityId, newPosition);

        // Broadcast to players near the new position (AoI), not the whole zone
        if (_webSocketServer != null && !string.IsNullOrEmpty(_zoneId))
        {
            float duration = 1f / state.Speed; // Match client move duration

            _webSocketServer.BroadcastToNearbyExcept(_spatialGrid, newPosition, AOI_RADIUS, entityId, new
            {
                type = "move_command",
                playerId = entityId,
                fromX = fromPosition.X,
                fromY = fromPosition.Y,
                toX = newPosition.X,
                toY = newPosition.Y,
                duration = duration
            });
        }
    }

    /// <summary>
    /// Move an NPC/enemy and broadcast it. Returns false (and does nothing) if the target tile
    /// isn't walkable, so no AI behavior or patrol can walk onto obstacles or off the map.
    /// </summary>
    public bool BroadcastNpcMovement(string npcId, TilePosition from, TilePosition to, float duration)
    {
        if (!IsWalkable(to))
            return false;

        if (_entities.TryGetValue(npcId, out var state))
        {
            state.Position = to;
        }
        _spatialGrid.UpdateEntity(npcId, to);

        OnEntityMove?.Invoke(npcId, from, to, duration);

        if (_webSocketServer != null && !string.IsNullOrEmpty(_zoneId))
        {
            _webSocketServer.BroadcastToNearby(_spatialGrid, to, AOI_RADIUS, new
            {
                type = "move_command",
                playerId = npcId,
                fromX = from.X,
                fromY = from.Y,
                toX = to.X,
                toY = to.Y,
                duration = duration
            });
        }

        return true;
    }

    public List<EntityStateDto> GetAllEntitiesSnapshot()
    {
        var snapshot = new List<EntityStateDto>();
        foreach (var kvp in _entities)
        {
            var state = kvp.Value;
            snapshot.Add(new EntityStateDto
            {
                playerId = state.EntityId,
                x = state.Position.X,
                y = state.Position.Y,
                status = state.Status
            });
        }
        return snapshot;
    }

    public WalkabilityData GetWalkabilityData()
    {
        return _walkability.GetWalkabilityData();
    }

    private bool IsWalkable(TilePosition position)
    {
        return _walkability.IsWalkable(position);
    }

    public Direction GetEntityFacing(string entityId)
    {
        return _entityFacing.GetValueOrDefault(entityId, Direction.Down);
    }

    /// <summary>
    /// Entity ids within radius of center that belong to THIS zone.
    /// </summary>
    public List<string> GetNearbyEntities(TilePosition center, int radius)
    {
        return _spatialGrid.QueryNearby(center, radius)
            .Where(id => _entities.ContainsKey(id))
            .ToList();
    }

    public void BroadcastEntityTurn(string entityId, Direction direction)
    {
        if (_webSocketServer != null && !string.IsNullOrEmpty(_zoneId))
        {
            var pos = GetEntityPosition(entityId);
            if (pos == null) return;

            _webSocketServer.BroadcastToNearbyExcept(_spatialGrid, pos, AOI_RADIUS, entityId, new
            {
                type = "entity_turned",
                playerId = entityId,
                direction = direction.ToString().ToLower()
            });

            //Console.WriteLine($"[MovementService] Broadcasted {entityId} turn to {direction}");
        }
    }

    public void SetEntityFacing(string entityId, Direction facing)
    {
        _entityFacing[entityId] = facing;
        //Console.WriteLine($"[MovementService] {entityId} now facing {facing}");
    }

    public AmberBackend.Zones.ZoneWalkability GetWalkability()
    {
        return _walkability;
    }

    /// <summary>
    /// Send a message to every player within AOI_RADIUS of a position (this zone's grid).
    /// </summary>
    public void BroadcastAround(TilePosition center, object message)
    {
        if (_webSocketServer == null || center == null) return;
        _webSocketServer.BroadcastToNearby(_spatialGrid, center, AOI_RADIUS, message);
    }

    /// <summary>
    /// Send a message to every player near an entity's current position.
    /// </summary>
    public void BroadcastAroundEntity(string entityId, object message)
    {
        BroadcastAround(GetEntityPosition(entityId), message);
    }

    private class EntityState
    {
        public string EntityId { get; set; }
        public TilePosition Position { get; set; }
        public float Speed { get; set; }
        public string Status { get; set; }
    }

    public enum Direction
    {
        Up,
        Down,
        Left,
        Right
    }
}