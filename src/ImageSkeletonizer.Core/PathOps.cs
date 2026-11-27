namespace ImageSkeletonizer.Core;

/// <summary>Operations that combine paths (used when dragging a line's end onto another line).</summary>
public static class PathOps
{
    /// <summary>
    /// Appends <paramref name="tail"/> to <paramref name="head"/>. The last node of head and the first of tail must
    /// be at the same place; they become one corner node.
    /// </summary>
    public static void Join(List<BezierNode> head, List<BezierNode> tail)
    {
        if (head.Count == 0) { head.AddRange(tail); return; }
        var joint = head[^1];
        joint.Out = joint.Pos + (tail[0].Out - tail[0].Pos);
        joint.Kind = NodeKind.Corner;
        head.AddRange(tail.Skip(1));
    }

    /// <summary>
    /// Continues the line <paramref name="p"/> (whose end at <paramref name="pEndIsLast"/> sits on node
    /// <paramref name="k"/> of <paramref name="q"/>) into <paramref name="q"/>: q is split at node k and p is joined
    /// to whichever part continues most straight from p. Returns the joined line and what is left of q (null when a
    /// closed q is used up completely).
    /// </summary>
    public static (BezierPath Joined, BezierPath? Remainder) SplitAndContinue(BezierPath p, bool pEndIsLast, BezierPath q, int k)
    {
        // Orient p so the end touching q is its last node.
        var head = (pEndIsLast ? p.Clone() : p.Reversed()).Nodes;
        var arrive = ArrivalDirection(head);
        var junction = q.Nodes[k];

        List<BezierNode> chosen;
        BezierPath? remainder = null;
        if (q.Closed)
        {
            // Cut the loop open at the junction: it runs from the junction all the way round back to it.
            var around = new List<BezierNode>();
            for (int i = 0; i <= q.Nodes.Count; i++) around.Add(q.Nodes[(k + i) % q.Nodes.Count].Clone());
            around[0].In = around[0].Pos;
            around[^1].Out = around[^1].Pos;
            var backwards = new BezierPath(around, false).Reversed().Nodes;
            chosen = Score(arrive, around) >= Score(arrive, backwards) ? around : backwards;
        }
        else
        {
            // Two halves, both starting at the junction.
            var forward = q.Nodes.Skip(k).Select(n => n.Clone()).ToList();
            var backward = q.Nodes.Take(k + 1).Select(n => n.Clone()).Reverse()
                .Select(n => new BezierNode(n.Pos, n.Out, n.In, n.Kind)).ToList();
            forward[0].In = forward[0].Pos;
            backward[0].In = backward[0].Pos;
            bool forwardOk = forward.Count >= 2, backwardOk = backward.Count >= 2;
            bool takeForward = forwardOk && (!backwardOk || Score(arrive, forward) >= Score(arrive, backward));
            chosen = takeForward ? forward : backward;
            var rest = takeForward ? backward : forward;
            if (rest.Count >= 2)
            {
                // The leftover keeps q's direction where possible.
                var restPath = takeForward ? new BezierPath(rest, false).Reversed() : new BezierPath(rest, false);
                restPath.Nodes[0].In = restPath.Nodes[0].Pos;
                restPath.Nodes[^1].Out = restPath.Nodes[^1].Pos;
                restPath.UserAdded = q.UserAdded;
                remainder = restPath;
            }
        }

        // Make sure p ends exactly on the junction, then join.
        head[^1].MoveBy(junction.Pos - head[^1].Pos);
        Join(head, chosen);
        head[0].In = head[0].Pos;
        head[^1].Out = head[^1].Pos;
        return (new BezierPath(head, false) { UserAdded = p.UserAdded && q.UserAdded }, remainder);
    }

    /// <summary>Direction of travel as the line arrives at its last node.</summary>
    private static Vec2 ArrivalDirection(List<BezierNode> nodes)
    {
        var end = nodes[^1];
        if ((end.Pos - end.In).LengthSquared > 1e-9) return (end.Pos - end.In).Normalized();
        return nodes.Count >= 2 ? (end.Pos - nodes[^2].Pos).Normalized() : new Vec2(0, 0);
    }

    /// <summary>How straight the line continues: 1 = straight on, -1 = doubling back.</summary>
    private static double Score(Vec2 arrive, List<BezierNode> leaving)
    {
        var start = leaving[0];
        var dir = (start.Out - start.Pos).LengthSquared > 1e-9 ? start.Out - start.Pos
            : leaving.Count >= 2 ? leaving[1].Pos - start.Pos : new Vec2(0, 0);
        return Vec2.Dot(arrive, dir.Normalized());
    }
}
