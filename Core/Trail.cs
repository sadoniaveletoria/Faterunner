using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace FateRunner.Core;

/// <summary>
/// The way the party leader flew, to be flown after them. Working out a new route to someone who keeps moving turns you
/// (and the camera) a little every time; their own path needs no working out, and only ever grows at the far end.
/// </summary>
public sealed class Trail
{
    /// <summary>Small, so corners aren't cut into the wall the leader went round.</summary>
    private const float Spacing = 5f;
    /// <summary>How far behind the leader to stay.</summary>
    public const float Gap = 12f;
    private const float Near = 8f;
    private const int Longest = 240;
    private readonly List<Vector3> points = new();
    private int sent; // points already handed out

    public void Clear() { points.Clear(); sent = 0; }

    /// <summary>Notes where the leader is now. A jump (teleport, lost sight) starts over.</summary>
    public void Add(Vector3 at)
    {
        if (points.Count > 0)
        {
            var step = Vector3.Distance(points[^1], at);
            if (step < Spacing) return;
            if (step > 60f) Clear();
        }
        points.Add(at);
        if (points.Count > Longest) { points.RemoveAt(0); sent = Math.Max(0, sent - 1); }
    }

    /// <summary>The trail from the point next to <paramref name="me"/> on (empty: nothing to fly yet), or null if we aren't near it.</summary>
    public List<Vector3>? Join(Vector3 me, Vector3 leader)
    {
        var near = points.FindLastIndex(p => Vector3.Distance(p, me) <= Near);
        if (near < 0) near = points.Count == 0 ? -1 : Enumerable.Range(0, points.Count).MinBy(i => Vector3.Distance(points[i], me));
        if (near < 0 || Vector3.Distance(points[near], me) > 30f) return null;
        // Next to a point: on to the one after it. Otherwise get to it first.
        sent = Vector3.Distance(points[near], me) <= Near ? near + 1 : near;
        return Extend(new(), leader) ?? new();
    }

    /// <summary>
    /// The route being flown plus what the leader has added since, or null if that's nothing. The point being flown to
    /// stays the same, so the heading doesn't change; points on a straight line are merged.
    /// </summary>
    public List<Vector3>? Extend(List<Vector3> route, Vector3 leader)
    {
        var any = false;
        for (; sent < points.Count && Vector3.Distance(points[sent], leader) >= Gap; sent++)
        {
            var p = points[sent];
            if (route.Count >= 2 && OffLine(route[^1], route[^2], p) < 0.5f) route[^1] = p; else route.Add(p);
            any = true;
        }
        return any ? route : null;
    }

    private static float OffLine(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var t = Math.Clamp(Vector3.Dot(p - a, ab) / Math.Max(0.01f, ab.LengthSquared()), 0f, 1f);
        return Vector3.Distance(p, a + ab * t);
    }
}
