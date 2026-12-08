using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using CsGameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace FateRunner.Core;

/// <summary>Stateless lookups and checks on game objects (by entity id, FATE membership, hostility, role).</summary>
internal static unsafe class GameObjects
{
    internal static IBattleChara? FateFriendly(ushort fateId)
        => Plugin.ObjectTable.OfType<IBattleChara>()
                 .FirstOrDefault(o => o.ObjectKind == ObjectKind.BattleNpc && FateIdOf(o) == fateId && o.MaxHp > 0 && !IsEnemy(o));

    internal static ushort FateIdOf(IGameObject o) => ((CsGameObject*)o.Address)->FateId;

    internal static bool IsEnemy(IGameObject o)
        => o is IBattleChara b && ActionManager.ClassifyTarget((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)b.Address) == ActionManager.TargetCategory.Enemy;

    internal static bool IsMelee(IBattleChara me)
        => Plugin.Data.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(me.ClassJob.RowId, out var j) && j.Role is 1 or 2;

    internal static IGameObject? Find(uint entityId)
        => entityId == 0 || entityId == 0xE0000000 ? null : FindById(entityId);

    internal static IGameObject? FindById(uint entityId)
        => Plugin.ObjectTable.FirstOrDefault(o => o.EntityId == entityId && o.IsTargetable);
}
