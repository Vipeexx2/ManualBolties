using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
#if SPT5
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
#endif

namespace ManualBoltReload;

[BepInPlugin("com.vipeexx2.manualboltreload", "ManualBolties", "2.0.0")]
#if SPT5
[BepInDependency("com.sptushonka.core", ">=5.0.1")]
public sealed class Plugin : BasePlugin
#else
[BepInDependency("com.SPT.core", "4.1.0")]
public sealed class Plugin : BaseUnityPlugin
#endif
{
    internal static ManualLogSource LogSource { get; private set; } = null!;
    internal static ConfigEntry<bool> ManualLoading { get; private set; } = null!;
    internal static ConfigEntry<bool> FirstRoundClick { get; private set; } = null!;
    internal static ConfigEntry<bool> ManualBolt { get; private set; } = null!;
    internal static ConfigEntry<bool> AutoClose { get; private set; } = null!;
    internal static ConfigEntry<bool> IgnoreExtraClicks { get; private set; } = null!;
    internal static ConfigEntry<bool> ClickToStop { get; private set; } = null!;
    internal static ConfigEntry<bool> HoldToLoad { get; private set; } = null!;
    /// <summary>Hold the fire button to keep loading.</summary>
    internal static ConfigEntry<bool> HoldClick { get; private set; } = null!;
    internal static ConfigEntry<KeyboardShortcut> BoltKey { get; private set; } = null!;
    internal static ConfigEntry<bool> SmoothLever { get; private set; } = null!;
    internal static ConfigEntry<bool> SteadyMosin { get; private set; } = null!;

#if SPT5
    public override void Load()
    {
        LogSource = Log;
        SetUp(() => AddComponent<ReloadRunner>());
    }
#else
    private void Awake()
    {
        LogSource = Logger;
        SetUp(() => gameObject.AddComponent<ReloadRunner>());
    }
#endif

    private void SetUp(Action addRunner)
    {
        // Called "Enabled" up to 1.0.0.
        var enabled = Config.Bind("General", "Enabled", true, "");
        var wasOff = !enabled.Value;
        Config.Remove(enabled.Definition);

        var menu = new SettingsMenu(Config);
        ManualLoading = menu.Add("Reloading", "General", "Reload Overhaul - Rifles", true,
            "Turns the reloading part of the mod on or off for bolt-actions and lever-actions. On: the reload key or Tarkov's Detach magazine key opens the bolt, fire inserts one round, either key closes the bolt. Off: rifles reload normally and you only work the bolt by hand.");
        if (wasOff)
        {
            ManualLoading.Value = false;
        }

        FirstRoundClick = menu.Add("Reloading", "General", "Lever-Action First Round Needs Click", true,
            "When a lever-action like the Marlin MXLR is empty, the first round also waits for a click. Off: it goes in by itself after pressing reload. Does not affect bolt-actions.");
        AutoClose = menu.Add("Reloading", "General", "Close Bolt When Full", false,
            "Close the bolt by itself once the weapon is full or you run out of ammo. Off: it stays open until you press reload.");

        ManualBolt = menu.Add("After A Shot", "General", "Manual Bolt After Shot", true,
            "After a shot the bolt stays closed until you press the reload or unload chamber key. Applies to every bolt-action and lever-action weapon. Switching weapons or opening the inventory does not work the bolt.");

        BoltKey = menu.Add("Controls", "Controls", "Bolt Key", KeyboardShortcut.Empty,
            "An extra key or mouse button that works the bolt after a shot. The reload key keeps working too. With Hold Reload Key To Load on, holding it also loads.");
        HoldToLoad = menu.Add("Controls", "Controls", "Hold Reload Key To Load", false,
            "Hold the reload key or the Bolt Key to load round after round, let go to stop and close. Also goes on with a reload you started with a short press. A short press still works as usual.");
        HoldClick = menu.Add("Controls", "Controls", "Hold Left Click To Load", false,
            "While reloading, hold the fire button to load round after round, let go to stop. The gun stays open until you press reload. A short click still loads one round. With Click Again To Stop on, only a short click stops.");
        IgnoreExtraClicks = menu.Add("Controls", "Controls", "Ignore Extra Clicks", true,
            "A click only counts once the previous round is in, so clicking fast does not load more rounds than you want. Off: one more click is remembered while a round goes in.");
        ClickToStop = menu.Add("Controls", "Controls", "Click Again To Stop", false,
            "Clicking again while a round is going in finishes that round and closes the gun, so it is ready to fire. Such a click then never counts as another round, whatever Ignore Extra Clicks is set to.");

        SmoothLever = menu.Add("Animations", "Animations", "Smooth Lever-Action", true,
            "Softer starts, pauses and stops while reloading and cycling a lever-action like the Marlin MXLR.");
        SteadyMosin = menu.Add("Animations", "Animations", "Steady Mosin", true,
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
#if SPT5
                new OperationDurationPatch(),
#endif
                new AnimationSpeedPatch(),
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
            addRunner();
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
#if SPT5
    public ReloadRunner(IntPtr ptr) : base(ptr) { }
#endif

    private void Update()
    {
        ManualBoltReload.BoltKey.Tick();
        DetachKey.Tick();
        ReloadHold.Tick();
        FireHold.Tick();
        ReloadSession.TickCurrent();
        LeverReload.TickCurrent();
        BoltCycle.TickCurrent();
        UnboltedWeapons.Tick();
        HandShell.Tick();
    }
}
