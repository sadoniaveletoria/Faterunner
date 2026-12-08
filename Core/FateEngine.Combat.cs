using System;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace FateRunner.Core;

public sealed unsafe partial class FateEngine
{
    // ---------------- Combat ----------------

    private void Engage(IBattleChara me, IBattleChara mob)
    {
        var range = (GameObjects.IsMelee(me) ? cfg.MeleeRange : cfg.RangedRange) + mob.HitboxRadius;
        var dist = Vector3.Distance(me.Position, mob.Position);
        if (Plugin.Targets.Target?.GameObjectId != mob.GameObjectId) Plugin.Targets.Target = mob;
        if (dist > range)
        {
            if (cfg.UseWrath && Plugin.Condition[ConditionFlag.InCombat]) wrath.SetAutoRotation(true);
            mover.Step(mob.Position, Math.Max(1f, range - 1f), true, 999f);
            return;
        }
        if (nav.IsBusy) nav.Stop();
        if (cfg.UseWrath) wrath.SetAutoRotation(true);
        fighting = true;
        // The rotation won't open a fight on its own: auto-attack it once to pull.
        if (!Plugin.Condition[ConditionFlag.InCombat] && DateTime.UtcNow - lastAutoAttack > TimeSpan.FromSeconds(2))
        {
            lastAutoAttack = DateTime.UtcNow;
            ActionManager.Instance()->UseAction(ActionType.Action, 7, mob.GameObjectId);
        }
    }

    private void StopFighting()
    {
        if (!fighting) return;
        fighting = false;
        if (cfg.UseWrath) wrath.SetAutoRotation(false);
    }

    /// <summary>Something's hitting you outside a FATE (on the way): deal with it. True while fighting.</summary>
    private bool FightAttackers(IBattleChara me)
    {
        var attacker = Plugin.ObjectTable.OfType<IBattleChara>()
            .Where(o => o.IsTargetable && !o.IsDead && o.CurrentHp > 0 && o.TargetObjectId == me.GameObjectId && GameObjects.IsEnemy(o))
            .OrderBy(o => Vector3.Distance(o.Position, me.Position)).FirstOrDefault();
        if (attacker == null) return false;
        if (Mover.Mounted) { mover.Stop(); mover.GeneralAction(23, 1.5); }
        Engage(me, attacker);
        Status = $"Fighting off {attacker.Name.TextValue}";
        return true;
    }

    /// <summary>This FATE's enemies: ones attacking you first, then the nearest to <paramref name="around"/>.</summary>
    private IBattleChara? PickEnemy(IBattleChara me, ushort fateId, Vector3 around, float within)
    {
        var mobs = Plugin.ObjectTable.OfType<IBattleChara>()
            .Where(o => o.ObjectKind == ObjectKind.BattleNpc && o.IsTargetable && !o.IsDead && o.CurrentHp > 0 &&
                        GameObjects.FateIdOf(o) == fateId && GameObjects.IsEnemy(o) &&
                        Vector3.Distance(o.Position, around) <= within && Math.Abs(o.Position.Y - me.Position.Y) < 15f)
            .ToList();
        if (mobs.Count == 0) return null;
        var current = Plugin.Targets.Target is IBattleChara t ? mobs.FirstOrDefault(m => m.GameObjectId == t.GameObjectId) : null;
        if (current != null) return current; // finish what you started
        return mobs.OrderByDescending(m => m.TargetObjectId == me.GameObjectId)
                   .ThenBy(m => Vector3.Distance(m.Position, me.Position)).First();
    }

    private IGameObject? FatePickup(IBattleChara me, ushort fateId)
        => Plugin.ObjectTable.Where(o => o.ObjectKind == ObjectKind.EventObj && o.IsTargetable && GameObjects.FateIdOf(o) == fateId &&
                                         Vector3.Distance(o.Position, me.Position) < 40f)
                             .OrderBy(o => Vector3.Distance(o.Position, me.Position)).FirstOrDefault();
}
