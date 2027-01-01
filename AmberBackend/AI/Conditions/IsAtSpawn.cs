namespace AmberBackend.AI.Conditions
{
    /// <summary>
    /// Check if the entity is standing on its spawn point.
    /// </summary>
    public class IsAtSpawn : BehaviorNode
    {
        public override NodeStatus Execute(AIContext context)
        {
            return context.CurrentPosition == context.SpawnPosition
                ? NodeStatus.Success
                : NodeStatus.Failure;
        }
    }
}
