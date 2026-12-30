using AnimationSystem;
using EFT;
using UnityEngine;
using OpenBoltReload = EFT.Player.FirearmController.ReloadInternalMagWithOpenBoltOperation;

namespace ManualBoltReload;

/// <summary>
/// One manual reload of the local player's rifle. The game plays
/// RELOAD START (bolt opens) -> RELOAD IN (loops, one round per loop) -> RELOAD CLOSE CHAMBER.
/// We freeze the weapon animator in each RELOAD IN loop, while the hand is off screen fetching a round, until the player asks for a round or closes the bolt.
/// </summary>
internal sealed class ReloadSession
{
    private const float CloseBlendSeconds = 0.15f;

    // Pause here if a weapon never reports a round in hand. Known rifles report it at 0.06-0.31 and load it at 0.53-0.76.
    private const float LatestHoldTime = 0.33f;

    // The Mosin turns quickly at the moment it reports the round (0.313), so stopping there gives it a jolt. Here it
    // stands still for a moment, with the hand already down at the rig.
    private const float MosinHoldTime = 0.18f;

    /// <summary>Where to pause at the latest, by weapon template id. Reading the animations takes a moment.</summary>
    private static readonly Dictionary<string, float> HoldTimes = new();

    private static readonly int[] LoopStates =
    {
        Animator.StringToHash("Hands.RELOAD IN"),
        Animator.StringToHash("Hands.RELOAD IN INTERNAL"),
    };

    private static readonly int CloseState = Animator.StringToHash("Hands.RELOAD CLOSE CHAMBER");

    private bool _closing;

    /// <summary>The bolt is being closed, so the rest of the loading animation must not show or load a round.</summary>
    public static bool IsClosing(IntPtr operation) => Owns(operation) && Current!._closing;

    public static ReloadSession? Current { get; private set; }

    private readonly OpenBoltReload _op;
    private readonly Player.FirearmController _controller;
    private readonly IAnimator _animator;
    private readonly int _layer;

    private int _requested;
    private bool _close;

    private bool _sawLoop;
    private bool _finishingLoop;
    private bool _roundInHand;
    private float _lastTime;
    private readonly float _holdTime;
    private readonly AnimatorHold _freeze;

    private ReloadSession(OpenBoltReload op)
    {
        _op = op;
        _controller = op.Controller;
        _animator = op.FirearmsAnimator.Animator;
        _layer = FirearmsAnimator.HANDS_LAYER_INDEX;
        _freeze = new AnimatorHold(_animator);
        _holdTime = Plugin.SteadyMosin.Value ? HoldTimeFor(_controller) : LatestHoldTime;
    }

    /// <summary>Recognizes the Mosins by their loading animation, which modded ones share.</summary>
    private static float HoldTimeFor(Player.FirearmController controller)
    {
        var id = controller.Item.StringTemplateId;
        if (HoldTimes.TryGetValue(id, out var hold))
        {
            return hold;
        }

        var animator = UnboltedWeapons.UnityAnimator(controller);
        var events = animator == null ? new() : GunEvents.Read(animator, LoopStates[0]);
        if (events.Count == 0)
        {
            return LatestHoldTime;
        }

        var mosin = events.First("ShowAmmo") is > 0.310f and < 0.316f && events.First("AddAmmoInMag") is > 0.757f and < 0.763f;
        Plugin.LogSource.LogInfo($"{id} waits for a round at {(mosin ? "the Mosin's still point" : "the usual point")}.");
        return HoldTimes[id] = mosin ? MosinHoldTime : LatestHoldTime;
    }

    public static void Begin(OpenBoltReload op)
    {
        Current?._freeze.ReleaseNow();
        Current = new ReloadSession(op);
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
            if (session.IsOver())
            {
                session._freeze.ReleaseGone();
                Current = null;
                return;
            }

            session.Tick();
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Manual reload stopped, the game finishes it normally: {ex}");
            Current = null;
            try { session._freeze.ReleaseNow(); } catch { /* the weapon is already gone */ }
        }
    }

    /// <summary>Fire button. A click while the previous round still goes in is not meant for the next one.</summary>
    public void Click()
    {
        if (!ReadyForClick && Plugin.ClickToStop.Value)
        {
            if (!FireHold.DecidesLater())
            {
                RequestClose();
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
    private bool ReadyForClick => !_finishingLoop && _requested <= _op.AmmoToLoadIntoMag;

    /// <summary>One more round. At most one is queued behind the one being inserted.</summary>
    public void RequestRound(bool held = false)
    {
        var pending = _requested - _op.AmmoToLoadIntoMag;
        if (_close || pending > (held ? 0 : 1))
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
    public bool Stopping => _close;

    /// <summary>Takes back the next round if the hand did not start on it yet.</summary>
    public void CancelNext()
    {
        if (_finishingLoop)
        {
            _requested = _op.AmmoToLoadIntoMag;
        }
    }

    /// <summary>Close the bolt, after the round currently being pushed in.</summary>
    public void RequestClose(bool letGo = false)
    {
        if (letGo)
        {
            CancelNext();
        }

        _close = true;
    }

    /// <summary>The next round just appeared in the hand, which the animation does off screen.</summary>
    public void OnRoundShown() => _roundInHand = true;

    public void OnRoundInserted()
    {
        _finishingLoop = true;
        _roundInHand = false;

        var stop = _close || (Plugin.AutoClose.Value && !_op.CanReload());
        if (stop)
        {
            _close = true;
            _op.FirearmsAnimator.SetCanReload(false);
        }
        else if (_sawLoop)
        {
            // The game closes the bolt after the last round. Keep it open until the player closes it.
            _op.FirearmsAnimator.SetCanReload(true);
        }
    }

    private bool IsOver()
    {
        if (_controller == null)
        {
            return true;
        }

        var current = _controller.CurrentOperation;
        return current == null || current.Pointer != _op.Pointer;
    }

    private void Tick()
    {
        // Set by opening the inventory or switching weapons, both of which wait for the reload to end.
        if (_op.ReloadAborted || _op._onHideAction != null)
        {
            _close = true;
            _requested = Math.Min(_requested, _op.AmmoToLoadIntoMag);
        }

        var state = _animator.GetCurrentAnimatorStateInfo(_layer);
        if (Array.IndexOf(LoopStates, state.fullPathHash) < 0 || _animator.IsInTransition(_layer))
        {
            _freeze.ReleaseNow();
            return;
        }

        _sawLoop = true;

        var time = state.normalizedTime - Mathf.Floor(state.normalizedTime);
        if (_finishingLoop && time < _lastTime)
        {
            _finishingLoop = false;
        }

        _lastTime = time;

        if (_finishingLoop || _op.AmmoToLoadIntoMag < _requested)
        {
            _freeze.ReleaseNow();
        }
        else if (_close)
        {
            Close();
        }
        else if (_roundInHand || time >= _holdTime)
        {
            _freeze.Hold();
        }
    }

    private void Close()
    {
        _op.FirearmsAnimator.SetCanReload(false);
        _op.Firearms.DestroyPatronInWeapon(0); // the round shown in the hand, which was not loaded
        GunEvents.Skip(UnboltedWeapons.UnityAnimator(_controller), _animator.GetCurrentAnimatorStateInfo(_layer).fullPathHash);
        _closing = true;
        _freeze.ReleaseNow();

        // Leave the loop now. Left alone it would play to its end and push in a round nobody asked for.
        var animator = (_animator as Il2CppObjectBase)?.TryCast<UnityAnimatorWrapper>()?.Animator;
        if (animator != null)
        {
            animator.CrossFadeInFixedTime(CloseState, CloseBlendSeconds, _layer, 0f);
        }
        else
        {
            _animator.Play(CloseState, _layer, 0f);
        }
    }
}
