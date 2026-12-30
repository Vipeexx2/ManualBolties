using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using LoadOp = EFT.Player.FirearmController.ReloadInternalMagOperation;

namespace ManualBoltReload;

/// <summary>
/// One reload of the local player's lever-action, loaded through the side gate with the action closed. The game plays
/// RELOAD START -> RELOAD IN (loops, one round each) -> RELOAD END. We freeze each loop until the player asks for a
/// round or stops. With an empty chamber it plays RELOAD FIRST, which
/// chambers one round, instead of RELOAD START.
/// </summary>
internal sealed class LeverReload
{
    // The round is pushed in at 0.31 of the loop, coming from off screen.
    private const float HoldTime = 0.06f;
    private const float FirstRoundHoldTime = 0.19f;
    private const float EndBlendSeconds = 0.2f;
    private const float PlainEndBlendSeconds = 0.15f;

    private static readonly int LoopState = Animator.StringToHash("Hands.RELOAD IN");
    private static readonly int FirstState = Animator.StringToHash("Hands.RELOAD FIRST");
    private static readonly int EndState = Animator.StringToHash("Hands.RELOAD END");

    private static readonly int ReloadTrigger = Animator.StringToHash("Reload");

    public static LeverReload? Current { get; private set; }

    private readonly LoadOp _op;
    private readonly Player.FirearmController _controller;
    private readonly AnimatorHold _freeze;
    private int _requested;
    private bool _stop;

    private bool _finishingLoop;
    private float _lastTime;

    // The round for the chamber is only taken from the rig once it is asked for, so stopping before that loads nothing.
    private bool _awaitingFirst;
    private bool _firstWanted;
    private bool _firstDeferred;
    private bool _insertingFirst;

    private LeverReload(LoadOp op)
    {
        _op = op;
        _controller = op.Controller;
        _freeze = new AnimatorHold(op.FirearmsAnimator.Animator);
        _awaitingFirst = LeverFirstTakenPatch.IsPutOff(op);
    }

    public static void Begin(LoadOp op)
    {
        Current?._freeze.ReleaseNow();
        Current = new LeverReload(op);
        if (Plugin.SmoothLever.Value)
        {
            SmoothStart.Blend(op.Controller, UnboltedWeapons.UnityAnimator(op.Controller));
        }
    }

    public static bool Owns(IntPtr operation) => Current != null && Current._op.Pointer == operation;

    public static void TickCurrent()
    {
        var session = Current;
        if (session == null)
        {
            return;
        }

        try
        {
            session.Tick();
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Manual loading stopped, the game finishes it normally: {ex}");
            Current = null;
            try
            {
                session._freeze.ReleaseNow();
                if (session._awaitingFirst)
                {
                    LeverFirstTakenPatch.Take(session._op);
                }
            }
            catch
            {
                // the weapon is already gone
            }
        }
    }

    /// <summary>Fire button. A click while the previous round still goes in is not meant for the next one.</summary>
    public void Click()
    {
        if (!ReadyForClick && Plugin.ClickToStop.Value)
        {
            if (!FireHold.DecidesLater())
            {
                RequestStop();
            }
        }
        else if (!Plugin.IgnoreExtraClicks.Value || ReadyForClick)
        {
            RequestRound();
        }
    }

    /// <summary>The key that only inserts. A press while the previous round still goes in never ends the reload.</summary>
    public void InsertRound()
    {
        if (!Plugin.IgnoreExtraClicks.Value || ReadyForClick)
        {
            RequestRound();
        }
    }

    /// <summary>Every round asked for so far is in.</summary>
    private bool ReadyForClick => _awaitingFirst
        || (!_finishingLoop && !_insertingFirst && _requested <= _op.AmmoToLoadIntoMag);

    /// <summary>One more round. At most one is queued behind the one being inserted.</summary>
    public void RequestRound(bool held = false)
    {
        if (_awaitingFirst)
        {
            _firstWanted = true;
            return;
        }

        var pending = _requested - _op.AmmoToLoadIntoMag;
        if (_stop || pending > (held ? 0 : 1))
        {
            return;
        }

        var loaded = _op.AmmoToLoadIntoMag + pending;
        if (loaded < _op._ammoPack.AmmoCount && _op._magazine.Count + loaded < _op._magazine.MaxCount)
        {
            _requested++;
        }
    }

    /// <summary>It is about to end.</summary>
    public bool Stopping => _stop;

    /// <summary>Takes back the next round if the hand did not start on it yet.</summary>
    public void CancelNext()
    {
        if (_finishingLoop || _insertingFirst)
        {
            _requested = _op.AmmoToLoadIntoMag;
        }
    }

    /// <summary>Stop, after the round currently being pushed in.</summary>
    public void RequestStop(bool letGo = false)
    {
        if (letGo)
        {
            CancelNext();
        }

        _stop = true;
    }

    /// <summary>Returns true if the round must not go into the chamber yet, because nobody asked for it.</summary>
    public bool DeferFirstRound()
    {
        if (_awaitingFirst)
        {
            _firstDeferred = true;
        }

        return _awaitingFirst;
    }

    /// <summary>The game ends the reload by itself after this round if it is marked as aborted.</summary>
    public void BeforeRoundInserted()
    {
        if (_stop)
        {
            _op.ReloadAborted = true;
        }
    }

    public void OnRoundInserted()
    {
        _finishingLoop = true;
        _requested = Math.Max(_requested, _op.AmmoToLoadIntoMag);
    }

    private void Tick()
    {
        // A full magazine or no more rounds also ends it: there is no bolt to close.
        var current = _controller == null ? null : _controller.CurrentOperation;
        if (current == null || current.Pointer != _op.Pointer)
        {
            Current = null;
            if (_controller != null)
            {
                _freeze.ReleaseNow();
                Settle.Begin(_controller);
            }
            else
            {
                _freeze.ReleaseGone();
            }

            return;
        }

        // Set by opening the inventory or switching weapons, both of which wait for the reload to end.
        if (_op.ReloadAborted || _op._onHideAction != null)
        {
            _stop = true;
        }

        var layer = FirearmsAnimator.HANDS_LAYER_INDEX;
        var animator = _op.FirearmsAnimator.Animator;
        var blending = animator.IsInTransition(layer);
        var state = blending ? animator.GetNextAnimatorStateInfo(layer) : animator.GetCurrentAnimatorStateInfo(layer);
        var time = state.normalizedTime - Mathf.Floor(state.normalizedTime);
        if (_awaitingFirst)
        {
            if (_stop)
            {
                Stop(state.fullPathHash);
                return;
            }

            var wait = AnimatorHold.Until(FirstRoundHoldTime, time, state.length);
            if (!blending && !_firstWanted && state.fullPathHash == FirstState)
            {
                if (!Plugin.FirstRoundClick.Value)
                {
                    _firstWanted = wait <= 0f;
                }
                else if (wait < AnimatorHold.SlowSeconds)
                {
                    _freeze.HoldIn(wait);
                    return;
                }
            }

            if (_firstWanted || state.fullPathHash == LoopState)
            {
                _awaitingFirst = false;
                LeverFirstTakenPatch.Take(_op);
                if (_op._ammoToChamber == null)
                {
                    Plugin.LogSource.LogWarning("The first round could not be taken from the rig.");
                    Stop(state.fullPathHash);
                    return;
                }
            }
        }

        _insertingFirst = state.fullPathHash == FirstState;
        if (!_awaitingFirst && _firstDeferred)
        {
            _firstDeferred = false;
            _freeze.Release();
            if (_stop)
            {
                _op.ReloadAborted = true;
            }

            _op.OnAddAmmoInChamber(); // may end the reload
            return;
        }

        if (state.fullPathHash != LoopState)
        {
            _freeze.Release();
            return;
        }

        if (time < _lastTime)
        {
            _finishingLoop = false;
        }

        _lastTime = time;

        if (!_finishingLoop && _op.AmmoToLoadIntoMag < _requested)
        {
            _freeze.Release();
        }
        else if (_stop)
        {
            Stop(state.fullPathHash);
        }
        else if (_finishingLoop)
        {
            _freeze.Release();
        }
        else if (!blending)
        {
            _freeze.HoldIn(AnimatorHold.Until(HoldTime, time, state.length));
        }
    }

    /// <summary>End now. Left alone, the loop would push in a round nobody asked for.</summary>
    private void Stop(int state)
    {
        Current = null;
        _freeze.ReleaseNow();
        Settle.Begin(_controller);
        _op.ReloadAborted = true;
        HandShell.Hide(_controller);
        var animator = UnboltedWeapons.UnityAnimator(_controller);
        animator?.ResetTrigger(ReloadTrigger); // still set if the reload animation did not begin yet
        if (state == LoopState)
        {
            GunEvents.Skip(animator, state);
        }
        else
        {
            GunEvents.SkipFirstRound(animator, state);
        }

        if (state != Animator.StringToHash(_op.FirearmsAnimator.FullIdleStateName))
        {
            animator?.CrossFadeInFixedTime(EndState, Plugin.SmoothLever.Value ? EndBlendSeconds : PlainEndBlendSeconds, FirearmsAnimator.HANDS_LAYER_INDEX, 0f);
        }

        _op.SwitchToIdle(); // moves the inserted rounds into the magazine
    }
}

public sealed class LeverReloadStartPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(LoadOp), nameof(LoadOp.Start), new[] { typeof(AmmoPack), typeof(Callback) });

    [PatchPostfix]
    private static void Postfix(LoadOp __instance)
    {
        try
        {
            if (Plugin.ManualLoading.Value && __instance.Player.IsYourPlayer && BoltAnimation.For(__instance.Controller).IsLever)
            {
                LeverReload.Begin(__instance);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not start manual loading: {ex}");
            if (LeverFirstTakenPatch.IsPutOff(__instance))
            {
                LeverFirstTakenPatch.Take(__instance);
            }
        }
    }
}

/// <summary>
/// With an empty chamber the game takes the first round from the rig as soon as the reload starts. Puts that off until
/// the round is asked for, so that nothing is loaded if the player stops before that.
/// </summary>
public sealed class LeverFirstTakenPatch : ModulePatch
{
    private static IntPtr _putOff;
    private static bool _taking;

    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LoadOp), nameof(LoadOp.Prepare));

    internal static bool IsPutOff(LoadOp operation) => _putOff != IntPtr.Zero && _putOff == operation.Pointer;

    /// <summary>Do what was put off.</summary>
    internal static void Take(LoadOp operation)
    {
        _taking = true;
        try
        {
            _putOff = IntPtr.Zero;
            operation.Prepare();
        }
        finally
        {
            _taking = false;
        }
    }

    [PatchPrefix]
    private static bool Prefix(LoadOp __instance)
    {
        if (_taking)
        {
            return true;
        }

        try
        {
            var weapon = __instance.Weapon;
            if (!Plugin.ManualLoading.Value || !__instance.Player.IsYourPlayer || !BoltAnimation.For(__instance.Controller).IsLever)
            {
                return true;
            }

            _putOff = IntPtr.Zero;
            if (!weapon.HasChambers || weapon.ChamberAmmoCount > 0 || weapon.MalfState.State != Weapon.EMalfunctionState.None)
            {
                return true;
            }

            _putOff = __instance.Pointer;
            return false;
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not put off the first round: {ex}");
            return true;
        }
    }
}

/// <summary>The first round of an empty rifle waits for a click like the others.</summary>
public sealed class LeverFirstRoundPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LoadOp), nameof(LoadOp.OnAddAmmoInChamber));

    [PatchPrefix]
    private static bool Prefix(LoadOp __instance) =>
        !(LeverReload.Owns(__instance.Pointer) && LeverReload.Current!.DeferFirstRound());
}

public sealed class LeverRoundPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LoadOp), nameof(LoadOp.AddAmmoToMag));

    [PatchPrefix]
    private static void Prefix(LoadOp __instance)
    {
        if (LeverReload.Owns(__instance.Pointer))
        {
            LeverReload.Current!.BeforeRoundInserted();
        }
    }

    [PatchPostfix]
    private static void Postfix(LoadOp __instance)
    {
        if (LeverReload.Owns(__instance.Pointer))
        {
            LeverReload.Current!.OnRoundInserted();
        }
    }
}
