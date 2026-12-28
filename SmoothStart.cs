using EFT;
using UnityEngine;
using Controller = EFT.Player.FirearmController;

namespace ManualBoltReload;

/// <summary>
/// The game cuts from the idle animation straight to the first one of the reload. This picks the same animation the
/// game is about to, by the same rules, and blends into it. If anything is unclear the game does it as usual.
/// </summary>
internal static class SmoothStart
{
    private const float BlendSeconds = 0.12f;

    /// <summary>Call right after the reload started, before the animator had a chance to react.</summary>
    public static void Blend(Controller controller, Animator? animator)
    {
        try
        {
            var layer = FirearmsAnimator.HANDS_LAYER_INDEX;
            if (animator == null || animator.IsInTransition(layer)
                || animator.GetCurrentAnimatorStateInfo(layer).fullPathHash
                    != Animator.StringToHash(controller.FirearmsAnimator.FullIdleStateName))
            {
                return;
            }

            // Not Animator.parameters: that has the engine build managed objects, which nothing in this game relies on.
            bool On(string name) => animator.GetBool(Animator.StringToHash(name));
            float Value(string name) => animator.GetFloat(Animator.StringToHash(name));
            if (!On("Reload") || !On("CanReload"))
            {
                return;
            }

            bool Has(string state) => animator.HasState(layer, Animator.StringToHash("Hands." + state));
            var target = Pick(On, Value, Has);
            if (target == null || !Has(target))
            {
                return;
            }

            animator.ResetTrigger(Animator.StringToHash("Reload")); // or it would start again after the reload
            animator.CrossFadeInFixedTime(Animator.StringToHash("Hands." + target), BlendSeconds, layer, 0f);
            Plugin.LogSource.LogInfo($"Reload started with {target}.");
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogWarning($"Could not smooth the start of the reload: {ex.Message}");
        }
    }

    private static string? Pick(Func<string, bool> on, Func<string, float> value, Func<string, bool> has)
    {
        const string start = "RELOAD START";
        if (has("RELOAD THROW"))
        {
            return start; // double-barrels
        }

        if (has("RELOAD START ALL"))
        {
            // MTs-255
            return value("AmmoInMag") < 1f && value("ShellsInWeapon") > 0f ? "RELOAD START ALL" : start;
        }

        if (value("AmmoInChamber") > 0f)
        {
            return start;
        }

        var open = on("BoltCatch");
        if (has("PA RELOAD FIRST"))
        {
            // M3: pump mode is 1, semi-auto is 5
            var mode = value("FireMode");
            return mode is > 0f and < 2f ? "PA RELOAD FIRST"
                : mode is > 4f and < 6f ? open ? "SA AMMO IN FIRST CATCH" : "SA AMMO IN FIRST NO CATCH"
                : null;
        }

        if (has("RELOAD FIRST CATCH ON"))
        {
            var practised = value("WeaponLevel") > 1f;
            return open ? practised ? "RELOAD FIRST CATCH 2" : "RELOAD FIRST CATCH ON"
                : practised ? "RELOAD FIRST 2" : "RELOAD FIRST";
        }

        if (has("RELOAD FIRST"))
        {
            return "RELOAD FIRST";
        }

        return has("LOAD ONE CATCH ON") ? open ? "LOAD ONE CATCH ON" : "LOAD ONE" : null;
    }
}
