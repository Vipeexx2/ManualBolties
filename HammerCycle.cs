using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using FireOp = EFT.Player.FirearmController.FireCylinderMagOperation;
using FireOpBase = EFT.Player.FirearmController.FireOperationBase;
using Spawn = EFT.Player.FirearmController.SpawnOperation;

namespace ManualBoltReload;

/// <summary>
/// One single-action shot of the local player's revolver, or a click on an empty one. The game plays FIRE or DRY FIRE and then FIRE ARM, where the thumb cocks
/// the hammer, and the shot only ends after that. This pauses in between until the player cocks it. In double action
/// the trigger does it and there is no such animation.
/// </summary>
internal sealed class HammerCycle
{
    // The last event of both, FireEnd, is at 0.90 and 0.80.
    private const float HoldTime = 0.96f;
    private const float BlendSeconds = 0.1f;

    internal static readonly int CockState = Animator.StringToHash("Hands.FIRE ARM");
    private static readonly int FireState = Animator.StringToHash("Hands.FIRE");
    private static readonly int DryFireState = Animator.StringToHash("Hands.DRY FIRE");

    // The weapon in hand that has to show its hammer down.
    private static Player.FirearmController? _down;

    public static HammerCycle? Current { get; private set; }

    private readonly FireOp _op;
    private readonly Player.FirearmController _controller;
    private readonly string _key;
    private readonly AnimatorHold _freeze;

    public bool Waiting { get; private set; } = true;

    /// <summary>The player is putting the weapon away.</summary>
    public bool Hiding { get; set; }

    public bool Fired => _op._isShotFired;

    private HammerCycle(FireOp op)
    {
        _op = op;
        _controller = op.Controller;
        _key = UnboltedWeapons.KeyOf(_controller);
        _freeze = new AnimatorHold(op.FirearmsAnimator.Animator);
    }

    public static void Begin(FireOp op)
    {
        Current?._freeze.ReleaseNow();
        Current = null;
        var animator = UnboltedWeapons.UnityAnimator(op.Controller);
        if ((op._dryFire && !Plugin.HammerAfterEmpty.Value) || op.Weapon.FireMode.FireMode == Weapon.EFireMode.doubleaction || animator == null
            || !animator.HasState(FirearmsAnimator.HANDS_LAYER_INDEX, CockState) || !RevolverReload.IsRevolver(op.Controller))
        {
            return;
        }

        Current = new HammerCycle(op);
        UnboltedWeapons.Remove(Current._key);
    }

    public static bool Owns(IntPtr operation) => Current != null && Current._op.Pointer == operation;

    public static bool Uses(Player.FirearmController controller) =>
        Current != null && Current._controller.Pointer == controller.Pointer;

    public static void TickCurrent()
    {
        var cycle = Current;
        if (cycle == null)
        {
            return;
        }

        try
        {
            cycle.Tick();
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Manual cocking stopped, the game does it normally: {ex}");
            Current = null;
            try { cycle._freeze.ReleaseNow(); } catch { /* the weapon is already gone */ }
        }
    }

    /// <summary>Let the animation run on into cocking the hammer.</summary>
    public void Cock()
    {
        Waiting = false;
        _freeze.Release();
    }

    private void Tick()
    {
        if (_controller == null)
        {
            // Gone from the hands without being put away, for example when the hideout closes for a raid.
            Current = null;
            _freeze.ReleaseGone();
            if (Waiting)
            {
                UnboltedWeapons.Add(_key, null);
            }

            return;
        }

        var current = _controller.CurrentOperation;
        if (current == null || current.Pointer != _op.Pointer)
        {
            Current = null;
            _freeze.ReleaseNow();

            // Jams go to their own operation and are left to the game.
            if (Waiting && current?.TryCast<Player.FirearmController.Idling>() != null)
            {
                UnboltedWeapons.Add(_key, null);
                ShowDown(_controller);
            }

            return;
        }

        if (!Waiting)
        {
            _freeze.Release();
            return;
        }

        if (!_op._isShotFired)
        {
            return;
        }

        var state = _op.FirearmsAnimator.Animator.GetCurrentAnimatorStateInfo(FirearmsAnimator.HANDS_LAYER_INDEX);
        var cocking = state.fullPathHash == CockState; // a long frame went past the pause
        if (!cocking && state.fullPathHash != FireState && state.fullPathHash != DryFireState)
        {
            return;
        }

        var wait = cocking ? 0f : AnimatorHold.Until(HoldTime, state.normalizedTime, state.length);
        var leaving = (Hiding && _op._plannedAction != null) || _op._openInventory;
        if (!leaving && _op._plannedAction != null)
        {
            Cock();
        }
        else if (!leaving)
        {
            _freeze.HoldIn(wait);
        }
        else if (wait > 0f)
        {
            _freeze.Release();
        }
        else
        {
            LeaveUncocked();
        }
    }

    /// <summary>
    /// Both wait for the shot to end, so end it here. The game's own FastForward would forget the weapon switch.
    /// </summary>
    private void LeaveUncocked()
    {
        UnboltedWeapons.Add(_key, null);
        Current = null;
        Waiting = false;
        _freeze.ReleaseNow();
        var animator = UnboltedWeapons.UnityAnimator(_controller);
        GunEvents.Skip(animator, CockState);
        animator?.CrossFadeInFixedTime(Animator.StringToHash(_op.FirearmsAnimator.FullIdleStateName), BlendSeconds,
            FirearmsAnimator.HANDS_LAYER_INDEX, 0f);
        _op.OnIdleStartEvent();
        ShowDown(_controller);
    }

    /// <summary>
    /// Show the hammer down until it is cocked. The hammer has an animation layer of its own for that. Drawing the weapon
    /// sends an event that cocks it, so once is not enough.
    /// </summary>
    public static void ShowDown(Player.FirearmController controller) => _down = controller;

    /// <summary>From here on the animations decide again.</summary>
    public static void StopShowing() => _down = null;

    public static void TickDown()
    {
        if (ReferenceEquals(_down, null))
        {
            return;
        }

        if (_down == null)
        {
            _down = null; // put away
            return;
        }

        try
        {
            var weapon = _down.FirearmsAnimator;
            if (weapon != null && AnimationControllerParametersTable.GetBoolArmed(weapon.Animator))
            {
                weapon.SetHammerArmed(false);
            }
        }
        catch (Exception ex)
        {
            _down = null;
            Plugin.LogSource.LogError($"Could not show the hammer down: {ex}");
        }
    }
}

/// <summary>Leaves the hammer down after the local player fires a revolver.</summary>
public sealed class HammerShotPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(FireOp), nameof(FireOp.Start), Type.EmptyTypes);

    [PatchPostfix]
    private static void Postfix(FireOp __instance)
    {
        try
        {
            if (Plugin.ManualHammer.Value && __instance.Player.IsYourPlayer)
            {
                HammerCycle.Begin(__instance);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not hold the hammer: {ex}");
        }
    }
}

/// <summary>Putting the revolver away must not cock it. HammerCycle ends the shot on its next update.</summary>
public sealed class HammerHidePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(FireOpBase), nameof(FireOpBase.HideWeapon));

    [PatchPostfix]
    private static void Postfix(FireOpBase __instance)
    {
        if (HammerCycle.Owns(__instance.Pointer))
        {
            HammerCycle.Current!.Hiding = true;
        }
    }
}

/// <summary>Drawing a revolver that was put away uncocked.</summary>
public sealed class HammerDrawPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(Spawn), nameof(Spawn.Start), new[] { typeof(GameAction) });

    [PatchPostfix]
    private static void Postfix(Spawn __instance)
    {
        try
        {
            // The animator may not be ready yet, so this can't ask it what kind of weapon it is.
            if (!__instance.Weapon.BoltAction && UnboltedWeapons.Contains(__instance.Controller))
            {
                HammerCycle.ShowDown(__instance.Controller);
                __instance.FirearmsAnimator.SetHammerArmed(false);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not draw the revolver uncocked: {ex}");
        }
    }
}
