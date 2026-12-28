using System.Reflection;
using AnimationSystem;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace ManualBoltReload;

/// <summary>
/// Every magazine has a number that picks its reload animation. The DVL-10, SV-98 and T-5000 only know number 0, and
/// with any other their quick reload never starts, which leaves the weapon stuck. Rifles from mods often combine their
/// animations with magazines copied from other guns, so give those the number the animations know.
/// </summary>
internal static class MagazineType
{
    // Only those three rifles, and modded ones built on them, have both of these.
    private static readonly int BoltState = Animator.StringToHash("Hands.FIRE RELOAD");
    private static readonly int QuickReloadState = Animator.StringToHash("Hands.RELOAD OUT ALL");

    private static bool _logged;

    public static void Correct(FirearmsAnimator firearms, ref int type)
    {
        if (type == 0)
        {
            return;
        }

        try
        {
            var animator = (firearms.Animator as Il2CppObjectBase)?.TryCast<UnityAnimatorWrapper>()?.Animator;
            var layer = FirearmsAnimator.HANDS_LAYER_INDEX;
            if (animator == null || !animator.HasState(layer, BoltState) || !animator.HasState(layer, QuickReloadState))
            {
                return;
            }

            if (!_logged)
            {
                _logged = true;
                Plugin.LogSource.LogInfo($"Magazine animation {type} is unknown to this rifle, using its only one.");
            }

            type = 0;
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not check the magazine animation: {ex}");
        }
    }
}

public sealed class NewMagazineTypePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(FirearmsAnimator), nameof(FirearmsAnimator.SetMagTypeNew));

    [PatchPrefix]
    private static void Prefix(FirearmsAnimator __instance, [HarmonyArgument(0)] ref int type) =>
        MagazineType.Correct(__instance, ref type);
}

public sealed class CurrentMagazineTypePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(FirearmsAnimator), nameof(FirearmsAnimator.SetMagTypeCurrent));

    [PatchPrefix]
    private static void Prefix(FirearmsAnimator __instance, [HarmonyArgument(0)] ref int type) =>
        MagazineType.Correct(__instance, ref type);
}
