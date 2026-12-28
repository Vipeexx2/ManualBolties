using EFT;
using UnityEngine;

namespace ManualBoltReload;

/// <summary>
/// The game allows shooting as soon as the last round is counted, while the hand is still on its way back.
/// Keeps the trigger blocked until the weapon is back in its idle animation.
/// </summary>
internal static class Settle
{
    private const float LongestSeconds = 3f;

    private static Player.FirearmController? _controller;
    private static float _until;

    public static void Begin(Player.FirearmController controller)
    {
        _controller = controller;
        _until = Time.time + LongestSeconds;
    }

    public static bool BlocksTrigger(Player? player)
    {
        if (ReferenceEquals(_controller, null))
        {
            return false;
        }

        var controller = player?.HandsController?.TryCast<Player.FirearmController>();
        if (controller != null && _controller != null && controller.Pointer == _controller.Pointer && Time.time < _until
            && controller.CurrentOperation?.TryCast<Player.FirearmController.Idling>() != null)
        {
            var layer = FirearmsAnimator.HANDS_LAYER_INDEX;
            var weapon = controller.FirearmsAnimator;
            var idle = Animator.StringToHash(weapon.FullIdleStateName);
            if (weapon.Animator.IsInTransition(layer)
                || weapon.Animator.GetCurrentAnimatorStateInfo(layer).fullPathHash != idle)
            {
                return true;
            }
        }

        _controller = null;
        return false;
    }
}
