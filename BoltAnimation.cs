using AnimationSystem;
using UnityEngine;
using Controller = EFT.Player.FirearmController;

namespace ManualBoltReload;

/// <summary>
/// The animation that works the bolt, with times as fractions of it, read from the game's animation events.
/// Lever-actions play the shot and the lever as one animation: Start lies between the two.
/// </summary>
internal sealed record BoltAnimation(int State, float Start, float Eject, float Feed)
{
    private const string MarlinMxlr = "67c6de3ce39861860909e8e5";

    // All bolt-actions eject at 0.31-0.39 of the animation and feed the next round at 0.35-0.54.
    private static readonly BoltAnimation Bolt = new(Animator.StringToHash("Hands.FIRE RELOAD"), 0f, 0.35f, 0.54f);
    private static readonly BoltAnimation Lever = new(Animator.StringToHash("Hands.FIRE"), 0.18f, 0.52f, 0.57f);

    // Cocking a revolver moves no rounds.
    private static readonly BoltAnimation Hammer = new(HammerCycle.CockState, 0f, float.MaxValue, float.MaxValue);

    public bool IsLever => Start > 0f;

    /// <summary>Lever-actions from mods, by weapon template id. Null: works like a bolt-action.</summary>
    private static readonly Dictionary<string, BoltAnimation?> Read = new();

    public static BoltAnimation For(Controller controller)
    {
        var id = controller.Item.StringTemplateId;
        if (id == MarlinMxlr)
        {
            return Lever;
        }

        if (!controller.Item.BoltAction)
        {
            return RevolverReload.IsRevolver(controller) ? Hammer : Bolt;
        }

        if (Read.TryGetValue(id, out var known))
        {
            return known ?? Bolt;
        }

        var animator = UnboltedWeapons.UnityAnimator(controller);
        if (animator == null || !animator.isInitialized)
        {
            return Bolt; // look again next time
        }

        var layer = FirearmsAnimator.HANDS_LAYER_INDEX;
        BoltAnimation? lever = null;
        if (!animator.HasState(layer, Bolt.State) && animator.HasState(layer, Lever.State))
        {
            var events = GunEvents.Read(animator, Lever.State);
            var open = events.FirstSound("BoltOut", "Lever", "PumpBack");
            if (open is > 0.05f)
            {
                // The same proportion as the Marlin.
                var eject = events.First("ShellEject", open.Value) ?? open.Value + 0.2f;
                lever = new BoltAnimation(Lever.State, open.Value * 0.58f, eject, events.First("AddAmmoInChamber", eject) ?? eject + 0.05f);
            }
            else if (events.Count > 0)
            {
                lever = Lever;
            }
        }

        Read[id] = lever;
        Plugin.LogSource.LogInfo($"{id} read from its animations: {lever?.ToString() ?? "bolt-action"}");
        return lever ?? Bolt;
    }
}
