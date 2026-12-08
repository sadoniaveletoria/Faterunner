using System;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;

namespace FateRunner.Core;

public sealed unsafe partial class FateEngine
{
    // ---------------- Travel ----------------

    private void TickTravel(IBattleChara me)
    {
        if (Fates.Get(currentId) is not { } f || f.State is not (FFXIVClientStructs.FFXIV.Client.Game.Fate.FateState.Running or FFXIVClientStructs.FFXIV.Client.Game.Fate.FateState.Preparing))
        {
            Enter(RunPhase.Choosing, "That FATE ended — picking another");
            return;
        }
        Current = f;
        if (Plugin.Condition[ConditionFlag.InCombat] && !Mover.Airborne && FightAttackers(me)) return;
        StopFighting();

        if (f.NeedsNpcStart && cfg.StartNpcFates && GameObjects.Find(f.MotivationNpc) is { } npc)
        {
            if (mover.Step(npc.Position, 4f)) Enter(RunPhase.StartNpc, $"Starting {f.Name}");
            else Status = $"To {f.Name} (start NPC): {mover.Status}";
        }
        else
        {
            // Inside the ring, a little in from the edge.
            var reach = Math.Clamp(f.Radius * 0.5f, 4f, 20f);
            var inRing = Fates.CurrentId == f.Id && Vector3.Distance(me.Position, f.Position) < f.Radius * 0.85f;
            if ((inRing && !Mover.Mounted) || mover.Step(f.Position, reach))
            {
                Enter(RunPhase.InFate, f.Name);
                return;
            }
            Status = $"To {f.Name}: {mover.Status}";
        }
        // Stuck getting there: leave it alone for a while.
        if (InPhase > TimeSpan.FromMinutes(4)) { Blacklist(f.Id, "took too long to reach"); Enter(RunPhase.Choosing, "Picking another FATE"); }
    }

    // ---------------- Starting an NPC FATE ----------------

    private void TickStartNpc(IBattleChara me)
    {
        if (Fates.Get(currentId) is not { } f) { Enter(RunPhase.Choosing, "That FATE is gone"); return; }
        if (f.Running) { Enter(RunPhase.InFate, f.Name); return; }
        if (HandleDialogs()) return;
        if (GameObjects.Find(f.MotivationNpc) is not { } npc) { Enter(RunPhase.Travel, $"Going to {f.Name}"); return; }
        if (!mover.Step(npc.Position, 4f)) { Status = $"To {f.Name} (start NPC): {mover.Status}"; return; }
        if (DateTime.UtcNow - lastInteract < TimeSpan.FromSeconds(2.5)) return;
        if (npcTries >= 4) { Blacklist(f.Id, "the NPC wouldn't start it"); Enter(RunPhase.Choosing, "Picking another FATE"); return; }
        npcTries++;
        Interact(npc);
        Status = $"Talking to start {f.Name}";
    }

    /// <summary>Clicks through the NPC dialog: speech bubbles, the first menu line, and "Yes".</summary>
    private bool HandleDialogs()
    {
        if (Game.Visible("SelectYesno")) { Game.Callback("SelectYesno", 0); return true; }
        if (Game.Visible("SelectString")) { Game.Callback("SelectString", 0); return true; }
        if (Game.ClickTalk()) return true;
        return false;
    }
}
