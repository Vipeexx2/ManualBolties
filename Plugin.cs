using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using UnityEngine;

namespace ManualBoltReload;

[BepInPlugin("com.vipeexx2.manualboltreload", "ManualBolties", "1.8.1")]
[BepInDependency("com.sptushonka.core", ">=5.0.1")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource LogSource { get; private set; } = null!;
    internal static ConfigEntry<bool> Enabled { get; private set; } = null!;
    internal static ConfigEntry<bool> FirstRoundClick { get; private set; } = null!;
    internal static ConfigEntry<bool> ManualBolt { get; private set; } = null!;
    internal static ConfigEntry<bool> AutoClose { get; private set; } = null!;
    internal static ConfigEntry<bool> SmoothLever { get; private set; } = null!;
    internal static ConfigEntry<bool> SteadyMosin { get; private set; } = null!;

    public override void Load()
    {
        LogSource = Log;
        Enabled = Config.Bind("General", "Enabled", true,
            "Reload key opens the bolt, fire inserts one round, reload key closes the bolt.");
        FirstRoundClick = Config.Bind("General", "Lever-Action First Round Needs Click", true,
            "When a lever-action like the Marlin MXLR is empty, the first round also waits for a click. Off: it goes in by itself after pressing reload. Does not affect bolt-actions.");
        ManualBolt = Config.Bind("General", "Manual Bolt After Shot", true,
            "After a shot the bolt stays closed until you press the reload or unload chamber key. Applies to every bolt-action and lever-action weapon. Switching weapons or opening the inventory does not work the bolt.");
        AutoClose = Config.Bind("General", "Close Bolt When Full", false,
            "Close the bolt by itself once the magazine is full or you run out of ammo.");

        SmoothLever = Config.Bind("Animations", "Smooth Lever-Action", true,
            "Softer starts, pauses and stops while reloading and cycling a lever-action like the Marlin MXLR.");
        SteadyMosin = Config.Bind("Animations", "Steady Mosin", true,
            "The Mosin waits for the next round at a point where the gun stands still, which avoids a jolt. Off: it waits a little later in the animation.");

        try
        {
            Startup.CheckGame();
            Startup.EnableAll(
                new ReloadStartPatch(),
                new RoundShownPatch(),
                new RoundInsertedPatch(),
                new ChamberOnClosePatch(),
                new LeverReloadStartPatch(),
                new LeverFirstTakenPatch(),
                new LeverFirstRoundPatch(),
                new LeverRoundPatch(),
                new OperationDurationPatch(),
                new DrawPatch(),
                new ShotStartPatch(),
                new ShotTriggerPatch(),
                new ShotHidePatch(),
                new ShotInventoryPatch(),
                new ReloadLockPatch(),
                new WeaponPartsLockPatch(),
                new NewMagazineTypePatch(),
                new CurrentMagazineTypePatch(),
                new InputPatch());
            AddComponent<ReloadRunner>();
            LogSource.LogInfo("ManualBoltReload loaded.");
        }
        catch (Exception ex)
        {
            LogSource.LogError($"ManualBoltReload is off because it does not work with this SPT version, look for an update of the mod. Details: {ex}");
        }
    }
}

/// <summary>Drives the active reload and bolt cycle once per frame.</summary>
public sealed class ReloadRunner : MonoBehaviour
{
    public ReloadRunner(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        ReloadSession.TickCurrent();
        LeverReload.TickCurrent();
        BoltCycle.TickCurrent();
        UnboltedWeapons.Tick();
        HandShell.Tick();
    }
}
