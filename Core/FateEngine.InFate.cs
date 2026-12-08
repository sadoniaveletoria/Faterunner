using System;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace FateRunner.Core;

public sealed unsafe partial class FateEngine
{
    // ---------------- In the FATE ----------------

    private void TickInFate(IBattleChara me)
    {
        var f = Fates.Get(currentId);
        if (f == null || f.State is not FFXIVClientStructs.FFXIV.Client.Game.Fate.FateState.Running)
        {
            // Hand-in FATE ended: hand in anything left first? No — the game takes nothing after it ends.
            StopFighting();
            FatesDone++;
            Enter(RunPhase.AfterFate, "FATE done");
            return;
        }
        Current = f;

        // Off the mount, and level-synced, once inside.
        if (Mover.Mounted || Mover.Airborne)
        {
            if (!mover.Step(f.Position, Math.Clamp(f.Radius * 0.5f, 4f, 20f))) { Status = $"{f.Name}: {mover.Status}"; return; }
        }
        // Level sync before fighting: over-level and un-synced, a FATE gives no reward. Step into the ring (the game
        // only lets you sync from inside it) and sync, retrying until the game confirms.
        if (Game.JobLevel > f.MaxLevel && !Fates.SyncedTo(f.Id))
        {
            if (syncStartedAt == DateTime.MinValue) syncStartedAt = DateTime.UtcNow;
            if (Fates.CurrentId != f.Id)
            {
                mover.Step(f.Position, Math.Max(3f, f.Radius * 0.4f), true, 999f);
                Status = $"{f.Name} — stepping into the ring to level sync";
                return;
            }
            if (DateTime.UtcNow - lastSync > TimeSpan.FromSeconds(1))
            {
                lastSync = DateTime.UtcNow;
                Fates.SyncTo(f.Id);
            }
            if (DateTime.UtcNow - syncStartedAt < TimeSpan.FromSeconds(10))
            {
                Status = $"{f.Name} — level syncing to Lv{f.MaxLevel}";
                return;
            }
            if (!syncWarned)
            {
                syncWarned = true;
                Plugin.Chat.PrintError($"[FateRunner] Couldn't level sync to {f.Name} — fighting anyway (no reward un-synced).");
            }
        }
        else { syncStartedAt = DateTime.MinValue; syncWarned = false; }

        switch (f.Kind)
        {
            case FateKind.HandIn: TickHandIn(me, f); return;
            case FateKind.Escort: TickEscort(me, f); return;
            default: TickFight(me, f, f.Position, f.Radius + 8f); return;
        }
    }

    /// <summary>Fight this FATE's enemies (attackers first, then nearest to <paramref name="around"/>). False if none.</summary>
    private bool TickFight(IBattleChara me, FateInfo f, Vector3 around, float within)
    {
        var mob = PickEnemy(me, f.Id, around, within);
        if (mob == null)
        {
            StopFighting();
            // Nothing to hit right now: wait near the middle for the next wave.
            if (Vector3.Distance(me.Position, f.Position) > Math.Max(6f, f.Radius * 0.5f)) mover.Step(f.Position, Math.Max(5f, f.Radius * 0.4f), true, 999f);
            Status = $"{f.Name} {f.Progress}% — waiting for enemies";
            return false;
        }
        Engage(me, mob);
        Status = $"{f.Name} {f.Progress}% — fighting {mob.Name.TextValue}";
        return true;
    }

    private void TickEscort(IBattleChara me, FateInfo f)
    {
        // The escorted NPC: the one who started it, else a friendly that belongs to this FATE.
        var npc = escortNpc != 0 ? GameObjects.FindById(escortNpc) : null;
        if (npc == null)
        {
            npc = GameObjects.Find(f.MotivationNpc) ?? GameObjects.FateFriendly(f.Id);
            escortNpc = npc?.EntityId ?? 0;
        }
        var anchor = npc?.Position ?? f.Position;
        if (PickEnemy(me, f.Id, anchor, 25f) is { } mob)
        {
            Engage(me, mob);
            Status = $"{f.Name} {f.Progress}% — protecting the escort from {mob.Name.TextValue}";
            return;
        }
        StopFighting();
        if (Vector3.Distance(me.Position, anchor) > 5f) mover.Step(anchor, 3f, true, 999f);
        Status = $"{f.Name} {f.Progress}% — following {npc?.Name.TextValue ?? "the escort"}";
    }

    private void TickHandIn(IBattleChara me, FateInfo f)
    {
        var have = Game.ItemCount(f.EventItem);
        var inCombat = Plugin.Condition[ConditionFlag.InCombat];
        var enemies = PickEnemy(me, f.Id, f.Position, f.Radius + 8f) != null;
        // Hand in a batch, or whatever you hold when it's nearly over / there's nothing left to kill.
        var turnIn = have > 0 && (have >= 10 || f.SecondsLeft < 60 || (!enemies && FatePickup(me, f.Id) == null)) && !inCombat;
        if (turnIn || handInStage > 0)
        {
            TickTurnIn(me, f, have);
            return;
        }
        // Items lying on the ground for this FATE: pick them up.
        if (!inCombat && FatePickup(me, f.Id) is { } item)
        {
            StopFighting();
            if (mover.Step(item.Position, 2.5f, true, 999f) && DateTime.UtcNow - lastInteract > TimeSpan.FromSeconds(2)) Interact(item);
            Status = $"{f.Name} {f.Progress}% — picking up ({have} held)";
            return;
        }
        if (!TickFight(me, f, f.Position, f.Radius + 8f)) Status = $"{f.Name} {f.Progress}% — {have} held, waiting for enemies";
        else Status += $" ({have} held)";
    }

    private void TickTurnIn(IBattleChara me, FateInfo f, int have)
    {
        StopFighting();
        if (Game.Visible("Request"))
        {
            // Put the item in the hand-in slot, then "Hand Over".
            if (handInStage < 2)
            {
                var slot = KeyItemSlot(f.EventItem);
                var request = Game.Addon("Request");
                if (slot >= 0 && request != null)
                    AgentInventoryContext.Instance()->OpenForItemSlot(InventoryType.KeyItems, slot, 0, request->Id);
                handInStage = 2;
                lastInteract = DateTime.UtcNow;
                return;
            }
            if (Game.Visible("ContextIconMenu")) { Game.Callback("ContextIconMenu", 0, 0, 1021003, 0, 0); return; }
            if (DateTime.UtcNow - lastInteract > TimeSpan.FromSeconds(0.8))
            {
                Game.Callback("Request", 0);
                lastInteract = DateTime.UtcNow;
                handInStage = 3;
            }
            return;
        }
        if (HandleDialogs()) return;
        if (handInStage == 3 && have == 0) { handInStage = 0; return; } // handed over
        if (handInStage >= 2 && DateTime.UtcNow - lastInteract > TimeSpan.FromSeconds(6)) handInStage = 0; // try again

        if (GameObjects.Find(f.ObjectiveNpc) is not { } npc) { handInStage = 0; Status = $"{f.Name} — can't find who takes the items"; return; }
        if (!mover.Step(npc.Position, 4f)) { Status = $"{f.Name} — taking {have} to {npc.Name.TextValue}: {mover.Status}"; return; }
        if (DateTime.UtcNow - lastInteract < TimeSpan.FromSeconds(2.5)) return;
        handInStage = 1;
        Interact(npc);
        Status = $"{f.Name} — handing in {have}";
    }

    private static int KeyItemSlot(uint itemId)
    {
        var im = InventoryManager.Instance();
        var keys = im == null ? null : im->GetInventoryContainer(InventoryType.KeyItems);
        if (keys == null) return -1;
        for (var i = 0; i < keys->Size; i++)
        {
            var s = keys->GetInventorySlot(i);
            if (s != null && s->ItemId == itemId && s->Quantity > 0) return i;
        }
        return -1;
    }
}
