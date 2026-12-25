using AmberBackend.Movement;
using Newtonsoft.Json;
using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;

namespace AmberBackend.Zones
{
    /// <summary>
    /// Handles player transitions between zones.
    /// </summary>
    public class ZoneTransitionService
    {
        private readonly ZoneManager _zoneManager;
        private readonly PlayerSessionManager _sessionManager;
        private readonly PlayerService _playerService;

        public ZoneTransitionService(ZoneManager zoneManager, PlayerSessionManager sessionManager, PlayerService playerService)
        {
            _zoneManager = zoneManager;
            _sessionManager = sessionManager;
            _playerService = playerService;
        }

        /// <summary>
        /// Transition a player from one zone to another.
        /// </summary>
        public void TransitionPlayer(string playerId, ZonePortal portal)
        {
            var session = _sessionManager.GetSession(playerId);
            if (session == null)
            {
                Console.WriteLine($"[ZoneTransition] Session not found for {playerId}");
                return;
            }

            // GetZone resolves world region ids (test_zone, west_zone) to the overworld
            var sourceZone = _zoneManager.GetZone(portal.SourceZoneId);
            var destZone = _zoneManager.GetZone(portal.DestinationZoneId);

            if (sourceZone == null || destZone == null)
            {
                Console.WriteLine($"[ZoneTransition] Invalid zones: {portal.SourceZoneId} -> {portal.DestinationZoneId}");
                return;
            }

            // Always use the canonical ids from here on, so sessions and broadcasts agree
            var sourceZoneId = sourceZone.ZoneId;
            var destZoneId = destZone.ZoneId;

            Console.WriteLine($"[ZoneTransition] Transitioning {playerId}: {sourceZoneId} -> {destZoneId}");

            // Save to database with new zone
            _playerService.UpdatePlayerPosition(playerId, portal.DestinationPosition, destZoneId);

            // Remove from source zone
            sourceZone.RemovePlayer(playerId);

            // Notify other players in source zone
            if (session.WebSocket.State == WebSocketState.Open)
            {
                var removeMsg = new { type = "entity_removed", playerId = playerId };
                BroadcastToZoneExcept(sourceZoneId, playerId, removeMsg);
            }

            // Add to destination zone
            destZone.AddPlayer(playerId, portal.DestinationPosition);
            _sessionManager.SetPlayerZone(playerId, destZoneId);

            // Send zone change message to client
            SendZoneChangeMessage(session.WebSocket, destZoneId, portal.DestinationPosition);

            Console.WriteLine($"[ZoneTransition] {playerId} entered {destZoneId} at ({portal.DestinationPosition.X}, {portal.DestinationPosition.Y})");
        }

        private void SendZoneChangeMessage(WebSocket ws, string newZoneId, TilePosition spawnPos)
        {
            var msg = new
            {
                type = "zone_change",
                zoneId = newZoneId,
                x = spawnPos.X,
                y = spawnPos.Y
            };

            var json = JsonConvert.SerializeObject(msg);
            var buffer = Encoding.UTF8.GetBytes(json);

            try
            {
                ws.SendAsync(buffer, WebSocketMessageType.Text, true, CancellationToken.None).Wait();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ZoneTransition] Error sending zone change: {ex.Message}");
            }
        }

        /// <summary>
        /// Transition a player to a destination zone at a specific position (used for edge-crossing).
        /// </summary>
        public void TransitionPlayerToZone(string playerId, string sourceZoneId, string destZoneId, TilePosition destPosition)
        {
            var session = _sessionManager.GetSession(playerId);
            if (session == null)
            {
                Console.WriteLine($"[ZoneTransition] Session not found for {playerId}");
                return;
            }

            var sourceZone = _zoneManager.GetZone(sourceZoneId);
            var destZone = _zoneManager.GetZone(destZoneId);

            if (sourceZone == null || destZone == null)
            {
                Console.WriteLine($"[ZoneTransition] Invalid zones: {sourceZoneId} -> {destZoneId}");
                return;
            }

            Console.WriteLine($"[ZoneTransition] Edge-crossing {playerId}: {sourceZoneId} -> {destZoneId} at ({destPosition.X},{destPosition.Y})");

            // Save to DB with new zone
            _playerService.UpdatePlayerPosition(playerId, destPosition, destZoneId);

            // Remove from source zone (mobs targeting this player will lose them)
            sourceZone.RemovePlayer(playerId);

            // Notify other players in source zone
            if (session.WebSocket.State == WebSocketState.Open)
            {
                var removeMsg = new { type = "entity_removed", playerId = playerId };
                BroadcastToZoneExcept(sourceZoneId, playerId, removeMsg);
            }

            // Add to destination zone
            destZone.AddPlayer(playerId, destPosition);
            _sessionManager.SetPlayerZone(playerId, destZoneId);

            // Tell the client
            SendZoneChangeMessage(session.WebSocket, destZoneId, destPosition);

            Console.WriteLine($"[ZoneTransition] {playerId} entered {destZoneId} at ({destPosition.X},{destPosition.Y})");
        }

        private void BroadcastToZoneExcept(string zoneId, string excludePlayerId, object message)
        {
            var json = JsonConvert.SerializeObject(message);
            var buffer = Encoding.UTF8.GetBytes(json);

            var sessions = _sessionManager.GetPlayersInZone(zoneId);
            foreach (var session in sessions)
            {
                if (session.PlayerId == excludePlayerId)
                    continue;

                if (session.WebSocket.State == WebSocketState.Open)
                {
                    try
                    {
                        session.WebSocket.SendAsync(buffer, WebSocketMessageType.Text, true, CancellationToken.None).Wait();
                    }
                    catch { }
                }
            }
        }
    }
}