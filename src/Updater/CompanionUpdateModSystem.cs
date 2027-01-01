using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace VscnLanguagePackUpdater;

public abstract class CompanionUpdateModSystem : ModSystem
{
    private readonly ManagedMod companion;
    private StartupPackages? startup;
    private ClientUpdates? clientUpdates;

    private protected CompanionUpdateModSystem(ManagedMod companion) => this.companion = companion;

    public override double ExecuteOrder() => -11000;

    public override void StartPre(ICoreAPI api)
    {
        if (api is ICoreClientAPI client)
        {
            StartupPackages.PrepareClient(client);
            return;
        }
        if (api is not ICoreServerAPI server) return;

        if (server.Server.IsDedicated)
        {
            // VS disables mismatched client versions of advertised universal mods, even when optional.
            Mod.Info!.Side = EnumAppSide.Server;
            if (AppContext.TryGetSwitch(UpdaterConstants.ServerStartupSwitch, out var handled) && handled) return;
        }

        // Both ZIPs contain this class, in separate assemblies. The API cache is shared per world.
        if (!api.ObjectCache.TryAdd(UpdaterConstants.ServerStartupSwitch, true)) return;
        startup = new StartupPackages();
        startup.Prepare(server);
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        const string key = "VSCN.ClientUpdateTargets";
        // Both ZIPs share the API cache but have different CLR types. Register one command and timer.
        if (api.ObjectCache.GetValueOrDefault(key) is HashSet<string> targets)
        {
            targets.Add(companion.Id);
            return;
        }
        var automatic = new HashSet<string> { companion.Id };
        api.ObjectCache[key] = automatic;
        clientUpdates = new ClientUpdates(api);
        clientUpdates.Start(automatic);
    }

    public override void Dispose()
    {
        startup?.Dispose();
        clientUpdates?.Dispose();
        base.Dispose();
    }
}
