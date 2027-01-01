## Workflow rules
- Never commit or push to master. Always work on a branch named claude/<short-task-name>.
- When done: commit, push, and open a PR with `gh pr create` describing what changed and how to test it. Then stop. I review and merge on GitHub.
- Never run ssh, scp, or anything against the EC2 server or its database.
- Database changes go in migrations/YYYY-MM-DD_<name>.sql, each with a matching _revert.sql. Never apply them; I do that after merging.
- Merging to master deploys to production through GitHub Actions, so keep PRs small and focused.

## Project facts
- Server-authoritative MMORPG backend: .NET WebSocket server, PostgreSQL, Docker on AWS EC2.
- One continuous overworld zone ("overworld") built from all zones with zone_type='world'. Instances (e.g. town_1) are separate Zones with their own SpatialGrid.
- Coordinates are continuous world tiles; each region is 100x100 (test_zone x 0..99, west_zone x -100..-1).
- Walkability comes from the zones table (bounds + obstacle_tiles) through ZoneWalkability. All NPC/AI movement must go through MovementService.BroadcastNpcMovement (or AIMove.TryStep), which refuses unwalkable tiles.
- Broadcasting is proximity-based (SpatialGrid, AOI_RADIUS 34). Interest management sends entity_spawned/entity_removed.
