using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;
using LoadOp = EFT.Player.FirearmController.ReloadCylinderMagOperation;

namespace ManualBoltReload;

/// <summary>
/// One reload of the local player's revolver. Normally it loops RELOAD IN, one round each. An empty one in practised
/// hands instead gets all rounds in one animation, RELOAD_INSERT_FISTFUL, which is frozen before each round.
/// </summary>
internal sealed class RevolverReload
{
    // The hand takes the next round from the rig at 0.05-0.06 of the loop, and the round counts at 0.23.
    private const float HoldTime = 0.05f;
    private const float HoldTimeInTransition = 0.12f;
    private const float EndBlendSeconds = 0.2f;

    // A click counts this long before the hand is ready for the next round.
    private const float EarlySeconds = 0.25f;

    internal static readonly int LoopState = Animator.StringToHash("Hands.RELOAD IN");
    internal static readonly int EndState = Animator.StringToHash("Hands.RELOAD END");
    private static readonly int FistfulState = Animator.StringToHash("Hands.RELOAD_INSERT_FISTFUL");
    private static readonly int FistfulAbortState = Animator.StringToHash("Hands.RELOAD_INSERT_FISTFUL_ABORT");

    /// <summary>Where to pause before each round of a fistful, by weapon template id.</summary>
    private static readonly Dictionary<string, List<float>> FistfulHoldTimes = new();

    public static RevolverReload? Current { get; private set; }

    private readonly LoadOp _op;
    private readonly Player.FirearmController _controller;
    private readonly AnimatorHold _freeze;
    private int _requested;
    private int _seenLoaded;
    private bool _stop;

    // The last round is in, but the cylinder stays open until the player closes it.
    private bool _heldOpen;

    private bool _finishingLoop;
    private bool _ready = true;
    private float _lastTime;

    private RevolverReload(LoadOp op)
    {
        _op = op;
        _controller = op.Controller;
        _freeze = new AnimatorHold(op.FirearmsAnimator.Animator);
    }

    public static bool IsRevolver(Player.FirearmController controller)
    {
        var weapon = controller.Item;

        // Revolver shotguns belong to ManualShotguns.
        if (weapon.WeapClass is "shotgun" or "grenadeLauncher"
            || weapon.AmmoCaliber is "Caliber12g" or "Caliber20g" or "Caliber23x75"
            || weapon.GetCurrentMagazine()?.TryCast<CylinderMagazine>() == null)
        {
            return false;
        }

        var animator = UnboltedWeapons.UnityAnimator(controller);
        var layer = FirearmsAnimator.HANDS_LAYER_INDEX;
        return animator != null && animator.HasState(layer, LoopState) && animator.HasState(layer, EndState);
    }

    public static void Begin(LoadOp op)
    {
        Current?._freeze.ReleaseNow();
        Current = new RevolverReload(op);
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
                if (session._heldOpen)
                {
                    session._op.FirearmsAnimator.SetCanReload(false);
                }

                session._freeze.ReleaseNow();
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

    /// <summary>Every round asked for so far is in.</summary>
    private bool ReadyForClick => _ready && _requested <= _op.AmmoToLoadIntoMag;

    /// <summary>One more round. At most one is queued behind the one being inserted.</summary>
    public void RequestRound(bool held = false)
    {
        var pending = _requested - _op.AmmoToLoadIntoMag;
        if (_stop || pending > (held ? 0 : 1))
        {
            return;
        }

        if (_requested < Math.Min(_op._ammoPack.AmmoCount, _op._freeCamorasIndexes.Count))
        {
            _requested++;
        }
    }

    /// <summary>It is about to end.</summary>
    public bool Stopping => _stop;

    /// <summary>Takes back the next round if the hand did not start on it yet.</summary>
    public void CancelNext()
    {
        if (!_ready)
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

    /// <summary>The game ends the reload by itself after this round if it is marked as aborted.</summary>
    public void BeforeRoundFinished()
    {
        if (_stop)
        {
            _op.ReloadAborted = true;
        }
    }

    /// <summary>
    /// After the last round the game ends the reload and closes the cylinder. Keep it open until the player closes it.
    /// </summary>
    public void AfterRoundFinished()
    {
        if (_op._reloadEnded && !_stop && !_op.ReloadAborted && _op._onHideAction == null && !Plugin.AutoClose.Value)
        {
            _heldOpen = true;
            _op.FirearmsAnimator.SetCanReload(true);
        }
    }

    private void Tick()
    {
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

        if (_op._reloadEnded && !_heldOpen)
        {
            _freeze.Release();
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
        var fistful = state.fullPathHash == FistfulState;
        if (!fistful && state.fullPathHash != LoopState)
        {
            _freeze.Release();
            return;
        }

        var loaded = _op.AmmoToLoadIntoMag;
        _requested = Math.Max(_requested, loaded);

        float wait;
        if (fistful)
        {
            var holds = HoldTimes();
            wait = loaded < holds.Count ? AnimatorHold.Until(holds[loaded], time, state.length) : float.MaxValue;
            _ready = wait <= EarlySeconds;
        }
        else
        {
            // The round counts early in the loop, the hand needs the rest of it to push it in.
            if (loaded != _seenLoaded)
            {
                _finishingLoop = true;
            }
            else if (time < _lastTime)
            {
                _finishingLoop = false;
            }

            _ready = !_finishingLoop;
            wait = _finishingLoop
                ? float.MaxValue
                : AnimatorHold.Until(blending ? HoldTimeInTransition : HoldTime, time, state.length);
        }

        _seenLoaded = loaded;
        _lastTime = time;

        if (loaded < _requested || (_stop && wait > 0f))
        {
            _freeze.Release();
        }
        else if (_stop) // and at a point where it can stop
        {
            Stop(state.fullPathHash, fistful, loaded);
        }
        else
        {
            _freeze.HoldIn(wait);
        }
    }

    private void Stop(int state, bool fistful, int loaded)
    {
        var animator = UnboltedWeapons.UnityAnimator(_controller);

        // After three rounds of a fistful the hand is empty, so there is nothing to put back.
        var putBack = fistful && !_heldOpen && loaded != 3 && animator?.HasState(FirearmsAnimator.HANDS_LAYER_INDEX, FistfulAbortState) == true;
        _freeze.Release();
        _op.ReloadAborted = true;
        _op.FirearmsAnimator.SetMasteringReloadAborted(putBack);
        _op.EndReload();
        if (_heldOpen)
        {
            _heldOpen = false; // the reload had already ended, so that did nothing
            _op.FirearmsAnimator.SetCanReload(false);
        }

        // Closing the cylinder ends the operation. The rest of this animation must not load or play anything.
        GunEvents.Skip(animator, state);
        animator?.CrossFadeInFixedTime(putBack ? FistfulAbortState : EndState, EndBlendSeconds, FirearmsAnimator.HANDS_LAYER_INDEX, 0f);
    }

    /// <summary>Just before each round goes in, but after the previous one counted. The last one is after all of them.</summary>
    private List<float> HoldTimes()
    {
        var id = _controller.Item.StringTemplateId;
        if (FistfulHoldTimes.TryGetValue(id, out var holds))
        {
            return holds;
        }

        holds = new List<float>();
        var animator = UnboltedWeapons.UnityAnimator(_controller);
        var events = animator == null ? new() : GunEvents.Read(animator, FistfulState);
        var previous = 0f;
        foreach (var item in events)
        {
            if (item.Name == "AddAmmoInMag")
            {
                holds.Add(Mathf.Max(previous + 0.02f, item.Time - 0.12f));
                previous = item.Time;
            }
        }

        if (holds.Count > 0)
        {
            // After the last round. From 0.95 on the game closes the cylinder.
            holds.Add(Mathf.Min(previous + 0.02f, 0.93f));
        }

        if (animator != null)
        {
            FistfulHoldTimes[id] = holds; // also if there are none, reading is slow
        }

        if (holds.Count > 0)
        {
            Plugin.LogSource.LogInfo($"{id} waits at {string.Join(", ", holds.Select(x => x.ToString("F2")))} of its full reload.");
        }

        return holds;
    }
}

/// <summary>Takes over when the local player starts loading a revolver.</summary>
public sealed class RevolverStartPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LoadOp), nameof(LoadOp.Start),
        new[] { typeof(AmmoPack), typeof(Callback), typeof(bool) });

    [PatchPostfix]
    private static void Postfix(LoadOp __instance)
    {
        try
        {
            if (Plugin.ManualRevolver.Value && __instance.Player.IsYourPlayer && RevolverReload.IsRevolver(__instance.Controller))
            {
                RevolverReload.Begin(__instance);
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not start manual loading: {ex}");
        }
    }
}

public sealed class RevolverRoundPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LoadOp), nameof(LoadOp.AddAmmoToMag));

    [PatchPrefix]
    private static void Prefix(LoadOp __instance)
    {
        if (RevolverReload.Owns(__instance.Pointer))
        {
            RevolverReload.Current!.BeforeRoundFinished();
        }
    }

    [PatchPostfix]
    private static void Postfix(LoadOp __instance)
    {
        if (RevolverReload.Owns(__instance.Pointer))
        {
            RevolverReload.Current!.AfterRoundFinished();
        }
    }
}

/// <summary>Once the cylinder is closing, what is left of the loading animation must not count as another round.</summary>
public sealed class RevolverClosingPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(LoadOp), nameof(LoadOp.OnAddAmmoInChamber));

    [PatchPrefix]
    private static bool Prefix(LoadOp __instance) =>
        !(RevolverReload.Owns(__instance.Pointer) && __instance._reloadEnded);
}
