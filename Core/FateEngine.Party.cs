using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FateRunner.Data;

namespace FateRunner.Core;

/// <summary>
/// Staying together in a party. The party leader's FateRunner picks what to do as usual and waits for the others; everyone
/// else's goes to the leader's zone, joins the FATE the leader is in, and helps with what the leader fights. Nothing is
/// sent between the two: it all comes from the game's own party list, so neither knows the other's relic progress.
/// </summary>
public sealed unsafe partial class FateEngine
{
    /// <summary>Close enough to count as together.</summary>
    private const float Together = 80f;
    private static readonly TimeSpan PartyPatience = TimeSpan.FromSeconds(60);

    /// <summary>A party member as the game's party list shows them. Object is null when they're too far away to be loaded.</summary>
    private sealed record Member(ulong Id, string Name, uint Zone, Vector3 Position, bool Alive, IBattleChara? Object)
    {
        public bool InCombat => Object != null && Object.StatusFlags.HasFlag(StatusFlags.InCombat);
        public bool Mounted => Object != null && ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)Object.Address)->IsMounted();
        /// <summary>On a mount, or casting one: about to set off.</summary>
        public bool SettingOff => Mounted || Object is { IsCasting: true } o && o.CastActionType == (byte)FFXIVClientStructs.FFXIV.Client.Game.ActionType.Mount;
    }

    private Member? leader;                     // who we're following, or null
    private List<Member> followers = new();     // when we lead: the others
    private ushort leaderFate;                  // the FATE the leader is in (0 = none)
    private ushort leaderRing;                  // the ring they're over, and since when
    private DateTime leaderRingSince, leaderWithUs, leaderMovedAt;
    private readonly Trail trail = new();       // the way the leader went, while in sight
    private Vector3 leaderAt, followTo = new(float.MaxValue);
    private readonly HashSet<ulong> waitedOut = new(); // members we stopped waiting for, until they're back with us
    private DateTime partyWaitSince = DateTime.MinValue;
    private string partyRole = "", leaderLog = "", waitLog = "";
    private Member? lastLeader;                 // the party list can be empty for a moment (zoning): keep them a little
    private DateTime lastLeaderAt = DateTime.MinValue;

    /// <summary>Doing what the party leader does instead of choosing for ourselves.</summary>
    public bool Following => leader != null;
    private bool Leading => followers.Count > 0;

    /// <summary>"following …" / "leading the party", or "" outside a party run.</summary>
    public string PartyNote => leader != null ? $"following {leader.Name}" : Leading ? "leading the party" : "";

    private void ResetParty()
    {
        trail.Clear();
        leaderFate = leaderRing = 0;
        leaderMovedAt = leaderWithUs = DateTime.UtcNow;
        followTo = new Vector3(float.MaxValue);
        waitedOut.Clear();
        partyWaitSince = DateTime.MinValue;
        partyRole = leaderLog = waitLog = "";
    }

    /// <summary>Why staying together can't work here, or null.</summary>
    private string? PartyProblem(string? requester)
        => cfg.StayWithLeader && requester == null && Plugin.Party.Length < 2 &&
           Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.ParticipatingInCrossWorldPartyOrAlliance]
            ? "\"Stay with the party leader\" can't work in a cross-world party: the game doesn't say where its members are. " +
              "Get on the same world and make a new party there, or turn the setting off (Travel & combat)."
            : null;

    /// <summary>Reads the party list: who leads, where everyone is, and which FATE the leader is in.</summary>
    private void UpdateParty(string? requester)
    {
        leader = null;
        followers = new();
        var list = Plugin.Party;
        if (!cfg.StayWithLeader || requester != null) { lastLeader = null; return; }
        if (list.Length < 2 || list.PartyLeaderIndex >= list.Length)
        {
            if (lastLeader != null && DateTime.UtcNow - lastLeaderAt < TimeSpan.FromSeconds(15)) { leader = lastLeader with { Object = null }; leaderWithUs = DateTime.UtcNow; }
            return;
        }
        var mine = Plugin.Player.ContentId;
        for (var i = 0; i < list.Length; i++)
        {
            if (list[i] is not { } p || (ulong)p.ContentId == mine) continue;
            var o = p.GameObject as IBattleChara;
            var m = new Member((ulong)p.ContentId, p.Name.TextValue, p.Territory.RowId, o?.Position ?? p.Position, p.CurrentHP > 0, o);
            if (i == list.PartyLeaderIndex) leader = m; else followers.Add(m);
        }
        if (leader == null) { lastLeader = null; return; } // we lead
        followers.Clear();

        var now = DateTime.UtcNow;
        lastLeader = leader;
        lastLeaderAt = now;
        if (Vector3.Distance(leader.Position, leaderAt) > 2f) { leaderAt = leader.Position; leaderMovedAt = now; }

        if (leader.Object != null && leader.Zone == (uint)Plugin.ClientState.TerritoryType) trail.Add(leader.Position); else trail.Clear();

        // The ring the leader stands in. Flying over one doesn't count: they're off the mount in a FATE they do, or, too
        // far away to see that, they've been there for a few seconds.
        var ring = leader.Zone != (uint)Plugin.ClientState.TerritoryType || leader.Mounted ? null
            : Fates.All().Where(f => f.Running && Flat(f.Position, leader.Position) <= f.Radius)
                   .OrderBy(f => Flat(f.Position, leader.Position)).FirstOrDefault();
        var id = ring?.Id ?? 0;
        if (id != leaderRing) { leaderRing = id; leaderRingSince = now; }
        leaderFate = id != 0 && (leader.Object != null || now - leaderRingSince > TimeSpan.FromSeconds(4)) ? id : (ushort)0;
        // Knocked out isn't leaving.
        if (leaderFate == currentId || !leader.Alive) leaderWithUs = now;
        LogLeader();
    }

    /// <summary>Logs where the leader is, when it changes; while they're out of sight also every 100y, to see that it keeps up.</summary>
    private void LogLeader()
    {
        var l = leader!;
        var line = $"zone {l.Zone}, {(l.Object != null ? "in sight" : $"out of sight near {MathF.Round(l.Position.X / 100) * 100:0}, {MathF.Round(l.Position.Z / 100) * 100:0}")}, " +
                   $"FATE {leaderFate}{(l.Alive ? "" : ", knocked out")}";
        if (line == leaderLog) return;
        leaderLog = line;
        Plugin.Log.Debug($"Party leader: {line}");
    }

    /// <summary>The leader's FATE, if it's one we'd join (not one you skipped or that we couldn't reach).</summary>
    private FateInfo? LeaderFate()
        => leaderFate != 0 && !blacklist.ContainsKey(leaderFate) && Fates.Get(leaderFate) is { Running: true } f ? f : null;

    private void AnnounceParty()
    {
        if (PartyNote == partyRole) return;
        partyRole = PartyNote;
        Plugin.Log.Debug($"Party: {(partyRole == "" ? "on our own" : Following ? "following the leader" : "leading")}");
        Plugin.Chat.Print($"[FateRunner] {(partyRole == "" ? "No party leader to stay with — carrying on alone" : Following ? $"Following {leader!.Name}: they pick the zone and FATEs" : "Leading the party: the others follow you")}.");
    }

    private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    // ---------------- Following ----------------

    /// <summary>The leader's zone, if it's one we can run FATEs in.</summary>
    private List<uint> LeaderZones()
        => FateZones.Get(leader!.Zone) != null && FateZones.Attuned(leader.Zone) ? new() { leader.Zone } : new();

    private string WaitingForLeader()
        => FateZones.Get(leader!.Zone) == null ? $"Waiting for {leader.Name} to go to a FATE zone"
         : $"Can't get to {leader.Name} in {FateZones.Name(leader.Zone)}{(FateZones.Attuned(leader.Zone) ? "" : " — no aetheryte attuned there")}";

    /// <summary>The leader went off without us (and not because they were knocked out).</summary>
    private bool LeaderLeft(double seconds) => Following && DateTime.UtcNow - leaderWithUs > TimeSpan.FromSeconds(seconds);

    /// <summary>How near the leader a crystal enemy must be for us to go for it ourselves.</summary>
    private const float ByLeader = 30f;

    /// <summary>The leader is in sight on foot, with no fight or FATE going: time for an enemy of our own right there.</summary>
    private bool LeaderIsFree => leader is { Object: not null, InCombat: false, SettingOff: false } && LeaderFate() == null;

    /// <summary>In the leader's zone: their FATE first, then what they fight, then a crystal enemy right by them, else stay close.</summary>
    private void TickFollow(IBattleChara me)
    {
        var lead = leader!;
        emptySince = DateTime.MinValue;
        if (LeaderFate() is { } fate)
        {
            StopFighting();
            GoTo(fate);
            return;
        }
        if (lead.InCombat && lead.Object!.TargetObject is IBattleNpc mob && !mob.IsDead && mob.CurrentHp > 0 && mob.IsTargetable && FateIdOf(mob) == 0 && IsEnemy(mob))
        {
            if (Mover.Mounted || Mover.Airborne || Vector3.Distance(me.Position, mob.Position) > 25f)
            {
                StopFighting();
                mover.Step(mob.Position, 15f);
                Status = $"Helping {lead.Name} with {mob.Name.TextValue}: {mover.Status}";
                return;
            }
            Engage(me, mob);
            Status = $"Helping {lead.Name} with {mob.Name.TextValue}";
            return;
        }
        if (Plugin.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat] && !Mover.Airborne && FightAttackers(me)) return;
        if (TryHunt(me, closeBy: true)) return;
        StopFighting();

        // Stay close, without a new route for every step they take, and without landing while they're still under way.
        var still = DateTime.UtcNow - leaderMovedAt > TimeSpan.FromSeconds(5);
        var off = Vector3.Distance(followTo, lead.Position);
        // Far behind, the exact spot matters less: fewer course changes.
        if (lead.SettingOff)
        {
            // Get going when they do, rather than once they're far away.
            if (mover.MountUp()) { Status = $"Mounting up with {lead.Name}"; return; }
            var ahead = Vector3.Distance(me.Position, lead.Position);
            if (ahead > 8f && mover.TakeOff()) { Status = $"Taking off after {lead.Name}"; return; }
            if (lead.Mounted && mover.FlyTrail(trail, lead.Position))
            {
                followTo = lead.Position;
                Status = $"Following {lead.Name} ({ahead:0}y)";
                return;
            }
            if (!nav.IsBusy && off > 10f) followTo = lead.Position;
        }
        if (off > (Flat(me.Position, lead.Position) > 80f ? 40f : 25f) || still && off > 4f) followTo = lead.Position;
        // In the air, height counts too: they may be right above, up a cliff their trail can't be joined through.
        var toGo = lead.SettingOff && Mover.Airborne ? Vector3.Distance(me.Position, followTo) - 20f : Flat(me.Position, followTo) - 35f;
        if (toGo > 0 || still && !lead.Mounted) mover.Step(followTo, 12f);
        var away = Vector3.Distance(me.Position, lead.Position);
        Status = lead.Object == null && away < 40f ? $"Next to where {lead.Name} should be, but can't see them — different instance?"
               : away > 35f ? $"Catching up with {lead.Name} ({away:0}y): {mover.Status}"
               : $"With {lead.Name} — waiting for what's next";
    }

    // ---------------- Leading ----------------

    /// <summary>
    /// True while the others should catch up or finish their fight. Each is waited for a minute, then not again until
    /// they're back with us (they may not be running FateRunner). <paramref name="leaving"/>: about to teleport, so only
    /// those still in this zone matter; the rest follow by teleport anyway.
    /// </summary>
    private bool WaitForParty(IBattleChara me, bool leaving)
    {
        var here = (uint)Plugin.ClientState.TerritoryType;
        var late = new List<Member>();
        foreach (var m in followers)
        {
            var near = m.Zone == here && Vector3.Distance(m.Position, me.Position) <= Together;
            if (near && m.Alive && !m.InCombat) { waitedOut.Remove(m.Id); continue; }
            if (waitedOut.Contains(m.Id) || leaving && m.Zone != here) continue;
            late.Add(m);
        }
        var log = late.Count == 0 ? "" : string.Join("; ", late.Select(m => $"member {followers.IndexOf(m) + 1}: " +
            (m.Zone != here ? $"in zone {m.Zone}" : !m.Alive ? "knocked out" : m.InCombat ? "fighting" : "too far")));
        if (log != waitLog) { waitLog = log; Plugin.Log.Debug(log == "" ? "Party: everyone's here" : $"Party: waiting for {log}"); }
        if (late.Count == 0) { partyWaitSince = DateTime.MinValue; return false; }
        var now = DateTime.UtcNow;
        if (partyWaitSince == DateTime.MinValue) partyWaitSince = now;
        if (now - partyWaitSince > PartyPatience)
        {
            foreach (var m in late) waitedOut.Add(m.Id);
            partyWaitSince = DateTime.MinValue;
            Plugin.Chat.Print($"[FateRunner] Not waiting any longer for {string.Join(", ", late.Select(m => m.Name))}.");
            return false;
        }
        if (nav.IsBusy) mover.Stop();
        Status = $"Waiting for {string.Join(", ", late.Select(m => m.Name))} ({(int)(PartyPatience - (now - partyWaitSince)).TotalSeconds}s)";
        return true;
    }
}
