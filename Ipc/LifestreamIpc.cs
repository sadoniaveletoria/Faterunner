using Dalamud.Plugin.Ipc;

namespace FateRunner.Ipc;

/// <summary>Lifestream teleport IPC (optional; FateRunner falls back to the native teleport).</summary>
public sealed class LifestreamIpc : IpcBase
{
    protected override string InternalName => "Lifestream";

    private readonly ICallGateSubscriber<uint, byte, bool> teleport;
    private readonly ICallGateSubscriber<bool> isBusy;
    private readonly ICallGateSubscriber<bool?> hasPrivateHouse;
    private readonly ICallGateSubscriber<bool?> hasApartment;
    private readonly ICallGateSubscriber<bool?> hasFcHouse;

    public LifestreamIpc()
    {
        var pi = Plugin.PluginInterface;
        teleport = pi.GetIpcSubscriber<uint, byte, bool>("Lifestream.Teleport");
        isBusy = pi.GetIpcSubscriber<bool>("Lifestream.IsBusy");
        hasPrivateHouse = pi.GetIpcSubscriber<bool?>("Lifestream.HasPrivateHouse");
        hasApartment = pi.GetIpcSubscriber<bool?>("Lifestream.HasApartment");
        hasFcHouse = pi.GetIpcSubscriber<bool?>("Lifestream.HasFreeCompanyHouse");
    }

    public bool Teleport(uint aetheryteId) => Safe(() => teleport.InvokeFunc(aetheryteId, 0), false, "Teleport");

    public bool IsBusy => Safe(() => isBusy.InvokeFunc(), false, "IsBusy");

    // Housing. The Has* calls return null when Lifestream doesn't know yet (e.g. it hasn't seen your estate info).
    public bool? HasPrivateHouse => Safe(() => hasPrivateHouse.InvokeFunc(), null, "HasPrivateHouse");
    public bool? HasApartment => Safe(() => hasApartment.InvokeFunc(), null, "HasApartment");
    public bool? HasFcHouse => Safe(() => hasFcHouse.InvokeFunc(), null, "HasFreeCompanyHouse");
}
