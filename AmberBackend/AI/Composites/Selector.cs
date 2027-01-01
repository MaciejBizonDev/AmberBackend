using System.Collections.Generic;

namespace AmberBackend.AI.Composites
{
    /// <summary>
    /// Runs the first child that doesn't fail. Children are listed by priority and checked from
    /// the top every tick, so a higher one (e.g. chase) can interrupt a lower one that is still
    /// running (e.g. patrol). Returns Failure if all fail.
    /// </summary>
    public class Selector : BehaviorNode
    {
        private readonly List<BehaviorNode> _children;
        private BehaviorNode _running;

        public Selector(params BehaviorNode[] children)
        {
            _children = new List<BehaviorNode>(children);
        }

        public override NodeStatus Execute(AIContext context)
        {
            foreach (var child in _children)
            {
                var status = child.Execute(context);

                if (status == NodeStatus.Failure)
                    continue;

                if (status == NodeStatus.Success)
                {
                    Reset();
                    return NodeStatus.Success;
                }

                if (_running != child)
                {
                    _running?.Reset();
                    _running = child;
                }
                return NodeStatus.Running;
            }

            // All children failed
            Reset();
            return NodeStatus.Failure;
        }

        public override void Reset()
        {
            _running = null;
            foreach (var child in _children)
            {
                child.Reset();
            }
        }
    }
}
