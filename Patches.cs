using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InputSystem;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using HarmonyLib;
using BoltFire = EFT.Player.FirearmController.BoltActionFireOperation;
using OpenBoltReload = EFT.Player.FirearmController.ReloadInternalMagWithOpenBoltOperation;

namespace ManualBoltReload;

/// <summary>Takes over when the local player starts loading single rounds into a bolt-action rifle.</summary>
public sealed class ReloadStartPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(OpenBoltReload), nameof(OpenBoltReload.Start), new[] { typeof(AmmoPack), typeof(Callback) });

    [PatchPostfix]
    private static void Postfix(OpenBoltReload __instance)
    {
        try
        {
            if (Plugin.ManualLoading.Value && __instance.Player.IsYourPlayer && __instance.Weapon.BoltAction)
            {
                ReloadSession.Begin(__instance);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not start manual reload: {ex}");
        }
    }
}

public sealed class RoundShownPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(OpenBoltReload), nameof(OpenBoltReload.OnShowAmmo));

    [PatchPrefix]
    private static bool Prefix(OpenBoltReload __instance) => !ReloadSession.IsClosing(__instance.Pointer);

    [PatchPostfix]
    private static void Postfix(OpenBoltReload __instance)
    {
        if (ReloadSession.Owns(__instance.Pointer))
        {
            ReloadSession.Current!.OnRoundShown();
        }
    }
}

public sealed class RoundInsertedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(OpenBoltReload), nameof(OpenBoltReload.AddAmmoToMag));

    [PatchPrefix]
    private static bool Prefix(OpenBoltReload __instance) => !ReloadSession.IsClosing(__instance.Pointer);

    [PatchPostfix]
    private static void Postfix(OpenBoltReload __instance)
    {
        if (ReloadSession.Owns(__instance.Pointer))
        {
            ReloadSession.Current!.OnRoundInserted();
        }
    }
}

/// <summary>
/// The game only chambers a round if at least one was loaded. Opening and closing the bolt without loading
/// would eject the chambered round and leave the chamber empty, so feed the next one from the magazine.
/// </summary>
public sealed class ChamberOnClosePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(OpenBoltReload), nameof(OpenBoltReload.SwitchToIdle));

    [PatchPrefix]
    private static void Prefix(OpenBoltReload __instance)
    {
        if (!ReloadSession.Owns(__instance.Pointer) || __instance.AmmoToLoadIntoMag > 0)
        {
            return;
        }

        try
        {
            var weapon = __instance.Weapon;
            var magazine = __instance._magazine;
            if (weapon.HasChambers && weapon.ChamberAmmoCount == 0 && magazine.Count > 0
                && magazine.IsAmmoCompatible(weapon.Chambers))
            {
                magazine.Cartridges.PopTo(__instance.Player.InventoryController, weapon.Chambers[0].CreateItemAddress());
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not chamber a round: {ex}");
        }
    }
}

/// <summary>Leaves the bolt uncycled after the local player fires any bolt-action weapon.</summary>
public sealed class ShotStartPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BoltFire), nameof(BoltFire.Start));

    [PatchPostfix]
    private static void Postfix(BoltFire __instance)
    {
        try
        {
            if (Plugin.ManualBolt.Value && __instance.Player.IsYourPlayer && __instance.Weapon.BoltAction)
            {
                BoltCycle.Begin(__instance);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not hold the bolt: {ex}");
        }
    }
}

/// <summary>Releasing the trigger normally cycles the bolt.</summary>
public sealed class ShotTriggerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BoltFire), nameof(BoltFire.SetTriggerPressed));

    [PatchPostfix]
    private static void Postfix(BoltFire __instance)
    {
        if (BoltCycle.Owns(__instance.Pointer) && BoltCycle.Current!.Waiting)
        {
            BoltCycle.Current.Apply();
        }
    }
}

/// <summary>Putting the weapon away must not work the bolt. BoltCycle ends the shot on its next update.</summary>
public sealed class ShotHidePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BoltFire), nameof(BoltFire.HideWeapon));

    [PatchPostfix]
    private static void Postfix(BoltFire __instance)
    {
        if (BoltCycle.Owns(__instance.Pointer))
        {
            BoltCycle.Current!.Hiding = true;
        }
    }
}

/// <summary>Opening the inventory normally works the bolt.</summary>
public sealed class ShotInventoryPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(BoltFire), nameof(BoltFire.SetInventoryOpened));

    [PatchPostfix]
    private static void Postfix(BoltFire __instance)
    {
        if (BoltCycle.Owns(__instance.Pointer) && BoltCycle.Current!.Waiting)
        {
            BoltCycle.Current.Apply();
        }
    }
}

/// <summary>No reload of any kind until the bolt has been worked.</summary>
public sealed class ReloadLockPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.CanStartReload));

    [PatchPostfix]
    private static void Postfix(Player.FirearmController __instance, ref bool __result)
    {
        if (__result && NeedsBolt(__instance))
        {
            __result = false;
        }
    }

    internal static bool NeedsBolt(Player.FirearmController controller) =>
        BoltCycle.Uses(controller) || HammerCycle.Uses(controller) || UnboltedWeapons.Contains(controller);
}

/// <summary>
/// Same for dragging ammo, magazines or parts in the inventory. The game already refuses this during a shot.
/// Moving the weapon itself stays possible.
/// </summary>
public sealed class WeaponPartsLockPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.CanExecute));

    [PatchPostfix]
    private static void Postfix(Player.FirearmController __instance, IInventoryOperation operation, ref bool __result)
    {
        if (!__result || !ReloadLockPatch.NeedsBolt(__instance) || !__instance.HasPartOfWeapon(operation))
        {
            return;
        }

        var item = (operation as Il2CppObjectBase)?.TryCast<IOneItemOperation>()?.Item1;
        if (item != null && item.Id != __instance.Item.Id)
        {
            __result = false;
        }
    }
}

#if SPT5 // SPT 4.1.7 has no such limit
/// <summary>
/// The bolt may stay as it is for as long as the player likes. All operations share one native body for this method,
/// so patch the base version, which fits every caller.
/// </summary>
public sealed class OperationDurationPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(Player.ObjectInHandsOperation), "GetMaxOperationDuration");

    [PatchPostfix]
    private static void Postfix(Player.ObjectInHandsOperation __instance, ref double __result)
    {
        if (ReloadSession.Owns(__instance.Pointer) || LeverReload.Owns(__instance.Pointer)
            || RevolverReload.Owns(__instance.Pointer) || BoltCycle.Owns(__instance.Pointer)
            || HammerCycle.Owns(__instance.Pointer))
        {
            __result = 1e9;
        }
    }
}
#endif

/// <summary>
/// After a shot, reload cycles the bolt. While the bolt is open, fire inserts a round and reload closes the bolt.
/// Follows the player's key binds.
/// </summary>
public sealed class InputPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(FirearmHandsInputTranslator), nameof(FirearmHandsInputTranslator.TranslateCommand));

    [PatchPrefix]
    private static bool Prefix(FirearmHandsInputTranslator __instance, ECommand command, ref InputNode.ETranslateResult __result)
    {
        if (!Handle(__instance, command))
        {
            return true;
        }

        __result = InputNode.ETranslateResult.Ignore;
        return false;
    }

    private static bool Handle(FirearmHandsInputTranslator translator, ECommand command)
    {
        if (ReloadHold.Swallows(command))
        {
            return true;
        }

        var session = ReloadSession.Current;
        if (session != null)
        {
            switch (command)
            {
                case ECommand.ToggleShooting:
                    session.Click();
                    return true;
                case ECommand.ReloadWeapon:
                    session.RequestClose();
                    return true;
                case ECommand.QuickReloadWeapon:
                    return true;
                default:
                    return false;
            }
        }

        var lever = LeverReload.Current;
        if (lever != null)
        {
            switch (command)
            {
                case ECommand.ToggleShooting:
                    lever.Click();
                    return true;
                case ECommand.ReloadWeapon:
                    lever.RequestStop();
                    return true;
                case ECommand.QuickReloadWeapon:
                    return true;
                default:
                    return false;
            }
        }

        var revolver = RevolverReload.Current;
        if (revolver != null)
        {
            switch (command)
            {
                case ECommand.ToggleShooting:
                    revolver.Click();
                    return true;
                case ECommand.ReloadWeapon:
                    revolver.RequestStop();
                    return true;
                case ECommand.QuickReloadWeapon:
                    return true;
                default:
                    return false;
            }
        }

        if (command == ECommand.ToggleShooting && Settle.BlocksTrigger(translator._player))
        {
            return true;
        }

        var hammer = HammerCycle.Current;
        if (hammer != null)
        {
            switch (command)
            {
                case ECommand.ToggleShooting:
                    return true;
                case ECommand.ReloadWeapon:
                case ECommand.QuickReloadWeapon:
                case ECommand.UnloadMagazine:
                case ECommand.ChamberUnload:
                    if (hammer.Waiting && hammer.Fired)
                    {
                        hammer.Cock();
                    }

                    return true;
                default:
                    return false;
            }
        }

        var cycle = BoltCycle.Current;
        if (cycle == null)
        {
            return UnboltedWeapons.Intercept(translator._player, command);
        }

        switch (command)
        {
            case ECommand.ToggleShooting:
                return cycle.Waiting;

            // With Ctrl or Alt held the game turns the reload key into one of the other two.
            case ECommand.ReloadWeapon:
            case ECommand.QuickReloadWeapon:
            case ECommand.UnloadMagazine:
            case ECommand.ChamberUnload:
                if (cycle.Waiting)
                {
                    cycle.Cycle();
                }

                return true;
            default:
                return false;
        }
    }
}