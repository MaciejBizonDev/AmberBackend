using AmberBackend.Movement;
using System;
using System.Collections.Generic;

public class NPCService
{
    private readonly Dictionary<string, NPC> _npcs = new Dictionary<string, NPC>();
    private readonly HashSet<string> _disabledNpcs = new HashSet<string>();
    private readonly Func<TilePosition, bool> _isWalkable;

    public event Action<string, TilePosition, TilePosition, float> OnNpcMove;

    public NPCService(Func<TilePosition, bool> isWalkable)
    {
        _isWalkable = isWalkable;
    }

    public void SpawnNpc(string npcId, TilePosition startPosition, List<TilePosition> patrolPath, float speed)
    {
        var npc = new NPC
        {
            NpcId = npcId,
            CurrentPosition = startPosition,
            PatrolPath = patrolPath,
            Speed = speed,
            CurrentPathIndex = 0
        };

        _npcs[npcId] = npc;
        Console.WriteLine($"[NPCService] Spawned NPC: {npcId}");

        if (!_isWalkable(startPosition))
        {
            Console.WriteLine($"[NPCService] WARNING: {npcId} spawned on an unwalkable tile ({startPosition.X},{startPosition.Y}) - it will not move. Fix its spawn point.");
        }
    }

    public void DisableNpc(string npcId)
    {
        _disabledNpcs.Add(npcId);
        Console.WriteLine($"[NPCService] Disabled patrol for {npcId}");
    }

    public void EnableNpc(string npcId)
    {
        _disabledNpcs.Remove(npcId);
        Console.WriteLine($"[NPCService] Enabled patrol for {npcId}");
    }

    public void Tick(float deltaTime)
    {
        foreach (var kvp in _npcs)
        {
            var npcId = kvp.Key;
            var npc = kvp.Value;

            // Skip disabled NPCs (AI-controlled)
            if (_disabledNpcs.Contains(npcId))
                continue;

            // Skip if no patrol path
            if (npc.PatrolPath == null || npc.PatrolPath.Count == 0)
                continue;

            npc.MoveTimer += deltaTime;
            if (npc.MoveTimer < 1f / npc.Speed)
                continue;

            npc.MoveTimer = 0f;

            var currentWaypoint = npc.PatrolPath[npc.CurrentPathIndex];

            if (npc.CurrentPosition.X == currentWaypoint.X &&
                npc.CurrentPosition.Y == currentWaypoint.Y)
            {
                // Reached waypoint, move to next
                npc.CurrentPathIndex = (npc.CurrentPathIndex + 1) % npc.PatrolPath.Count;
                continue;
            }

            var nextPos = GetNextWalkableStep(npc.CurrentPosition, currentWaypoint);
            if (nextPos == null)
            {
                // Both directions blocked: give up on this waypoint rather than stand still forever
                npc.CurrentPathIndex = (npc.CurrentPathIndex + 1) % npc.PatrolPath.Count;
                continue;
            }

            OnNpcMove?.Invoke(npcId, npc.CurrentPosition, nextPos, 1f / npc.Speed);
            npc.CurrentPosition = nextPos;
        }
    }

    /// <summary>
    /// One step toward the target: try X first, then Y. Returns null if both are blocked.
    /// </summary>
    private TilePosition GetNextWalkableStep(TilePosition from, TilePosition to)
    {
        int dx = Math.Sign(to.X - from.X);
        int dy = Math.Sign(to.Y - from.Y);

        if (dx != 0)
        {
            var stepX = new TilePosition(from.X + dx, from.Y);
            if (_isWalkable(stepX)) return stepX;
        }

        if (dy != 0)
        {
            var stepY = new TilePosition(from.X, from.Y + dy);
            if (_isWalkable(stepY)) return stepY;
        }

        return null;
    }

    private class NPC
    {
        public string NpcId { get; set; }
        public TilePosition CurrentPosition { get; set; }
        public List<TilePosition> PatrolPath { get; set; }
        public int CurrentPathIndex { get; set; }
        public float Speed { get; set; }
        public float MoveTimer { get; set; }
    }
}