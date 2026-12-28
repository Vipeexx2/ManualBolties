using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using Spawn = EFT.Player.FirearmController.SpawnOperation;

namespace ManualBoltReload;

/// <summary>
/// Drawing a weapon with an empty chamber and a loaded magazine normally works the bolt. The game has already moved
/// the round into the chamber when Start returns, the same as after a shot. So show the animator a chambered weapon,
/// which skips the bolt part of the draw, and leave the weapon unbolted.
/// </summary>
public sealed class DrawPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(Spawn), nameof(Spawn.Start), new[] { typeof(Il2CppSystem.Action) });

    [PatchPostfix]
    private static void Postfix(Spawn __instance)
    {
        try
        {
            var weapon = __instance.Weapon;
            if (__instance._ammoFromMagToChamber == null || !Plugin.ManualBolt.Value || !weapon.BoltAction
                || !__instance.Player.IsYourPlayer || !weapon.HasChambers
                || weapon.MalfState.State != Weapon.EMalfunctionState.None)
            {
                return;
            }

            // Without a bolt animation there is nothing to play later. An animator that is not ready can't tell.
            var animator = UnboltedWeapons.UnityAnimator(__instance.Controller);
            if (animator == null || (animator.isInitialized
                && !animator.HasState(FirearmsAnimator.HANDS_LAYER_INDEX, BoltAnimation.For(__instance.Controller).State)))
            {
                Plugin.LogSource.LogInfo("Drawn with an empty chamber, but this weapon has no bolt animation.");
                return;
            }

            UnboltedWeapons.Add(UnboltedWeapons.KeyOf(__instance.Controller), null);
            __instance._ammoFromMagToChamber = null;
            __instance.FirearmsAnimator.SetAmmoInChamber(weapon.ChamberAmmoCount);
            __instance.FirearmsAnimator.SetAmmoOnMag(weapon.GetCurrentMagazineCount());
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not keep the bolt still while drawing: {ex}");
        }
    }
}
