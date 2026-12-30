using EFT;
using EFT.InventoryLogic;
using UnityEngine;
using BoltFire = EFT.Player.FirearmController.BoltActionFireOperation;

namespace ManualBoltReload;

/// <summary>
/// One shot of the local player's bolt-action. The game waits to cycle the bolt while its BoltActionReload
/// animator flag is off (that is how holding the trigger delays it). We keep the flag off until reload is pressed.
/// </summary>
internal sealed class BoltCycle
{
    public static BoltCycle? Current { get; private set; }

    private readonly BoltFire _op;
    private readonly Player.FirearmController _controller;
    private readonly Weapon _weapon;
    private readonly string _key;
    private readonly BoltAnimation _bolt;
    private readonly AnimatorHold _freeze;

    private Ammo? _spent;
    private float _sampleTime;
    private float _sampleProgress;
    private float _lastProgress = -1f;
    private bool _started;

    public bool Waiting { get; private set; } = true;

    /// <summary>The player is putting the weapon away.</summary>
    public bool Hiding { get; set; }

    public bool Fired => _op._isShotFired;

    private BoltCycle(BoltFire op)
    {
        _op = op;
        _controller = op.Controller;
        _weapon = op.Weapon;
        _key = UnboltedWeapons.KeyOf(_controller);
        _bolt = BoltAnimation.For(_controller);
        _freeze = new AnimatorHold(op.FirearmsAnimator.Animator);
    }

    public static void Begin(BoltFire op)
    {
        var animator = UnboltedWeapons.UnityAnimator(op.Controller);
        if (animator == null || !animator.HasState(FirearmsAnimator.HANDS_LAYER_INDEX, BoltAnimation.For(op.Controller).State))
        {
            Current = null;
            return;
        }

        Current?._freeze.ReleaseNow();
        Current = new BoltCycle(op);
        UnboltedWeapons.Remove(Current._key);
        Current.Apply();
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
            Plugin.LogSource.LogError($"Manual bolt stopped, the game cycles it normally: {ex}");
            Current = null;
            try { cycle.Cycle(); cycle._freeze.ReleaseNow(); } catch { /* the weapon is already gone */ }
        }
    }

    /// <summary>Let the bolt cycle.</summary>
    public void Cycle()
    {
        Waiting = false;
        _freeze.Release();
        Apply();
    }

    /// <summary>The game rewrites the flag whenever the trigger changes, so it has to be set again after that.</summary>
    public void Apply() => _op.FirearmsAnimator.SetBoltActionReload(!Waiting);

    /// <summary>End the shot the way the game skips it, straight to what the player wants to do next.</summary>
    private void LeaveUnbolted()
    {
        UnboltedWeapons.Add(_key, _spent);
        Current = null;
        Cycle();
        _freeze.ReleaseNow();
        _op.FastForward();
    }

    /// <summary>The magazine is taken out before the bolt was worked, so the bolt has to stay as it is.</summary>
    public void LeaveForMagazine()
    {
        _spent ??= _op._singleShotData.AmmoToFire;
        LeaveUnbolted();
    }

    private void Tick()
    {
        if (_controller == null)
        {
            // Gone from the hands without being put away, for example when the hideout closes for a raid.
            Current = null;
            _freeze.ReleaseGone();
            if (Waiting && _spent != null)
            {
                UnboltedWeapons.Add(_key, _spent);
            }

            return;
        }

        var current = _controller.CurrentOperation;
        var over = current == null || current.Pointer != _op.Pointer;

        if (over)
        {
            Current = null;
            if (Waiting)
            {
                Cycle();
                _freeze.ReleaseNow();

                // The game went back to idle by itself. Jams go to their own operation and are left to the game.
                if (current?.TryCast<Player.FirearmController.Idling>() != null)
                {
                    Plugin.LogSource.LogInfo("The shot ended before the bolt was worked, the weapon stays unbolted.");
                    UnboltedWeapons.Add(_key, _spent);
                }
            }
            else
            {
                _freeze.ReleaseNow();
                Settle.Begin(_controller); // a click now would cut off the end of the animation
                if (_sampleTime > 0.1f)
                {
                    UnboltedWeapons.SetNormalRate(_weapon, _sampleProgress / _sampleTime);
                }
            }

            return;
        }

        if (!Waiting)
        {
            _freeze.Release();
            Start();
            Sample();
            return;
        }

        if (_op._isShotFired)
        {
            _spent ??= _op._singleShotData.AmmoToFire;
        }

        // Both wait for the shot to finish, so finish it without working the bolt.
        if ((Hiding && _op._plannedAction != null) || _op._openInventory)
        {
            if (_op._isShotFired)
            {
                LeaveUnbolted();
            }
        }
        else if (_op._plannedAction != null)
        {
            Cycle();
        }
        else if (_bolt.IsLever && _op._isShotFired)
        {
            // The flag does nothing here, the lever is part of the shot. Freeze the animation before it moves.
            var state = _op.FirearmsAnimator.Animator.GetCurrentAnimatorStateInfo(FirearmsAnimator.HANDS_LAYER_INDEX);
            if (state.fullPathHash == _bolt.State)
            {
                _freeze.HoldIn(AnimatorHold.Until(_bolt.Start, state.normalizedTime, state.length));
            }
        }
    }

    /// <summary>
    /// The animator only goes on to the bolt each time the length of the shot animation has passed again, even though
    /// that stands still by then. Without this it would react up to a third of a second late.
    /// </summary>
    private void Start()
    {
        if (_started || _bolt.IsLever || !_op._isShotFired || _weapon.MalfState.State != Weapon.EMalfunctionState.None)
        {
            return;
        }

        var animator = UnboltedWeapons.UnityAnimator(_controller);
        var layer = FirearmsAnimator.HANDS_LAYER_INDEX;
        if (animator == null || animator.IsInTransition(layer))
        {
            return;
        }

        var state = animator.GetCurrentAnimatorStateInfo(layer);
        if (state.fullPathHash == _bolt.State)
        {
            _started = true;
        }
        else if (state.normalizedTime >= 1f && (state.fullPathHash == ShotState || state.fullPathHash == SemiAutoShotState))
        {
            _started = true;
            animator.CrossFadeInFixedTime(_bolt.State, 0f, layer, 0f);
        }
    }

    private static readonly int ShotState = Animator.StringToHash("Hands.FIRE");
    private static readonly int SemiAutoShotState = Animator.StringToHash("Hands.SA FIRE");

    /// <summary>Measure how fast the game works the bolt, so that doing it after a weapon switch can match.</summary>
    private void Sample()
    {
        var state = _op.FirearmsAnimator.Animator.GetCurrentAnimatorStateInfo(FirearmsAnimator.HANDS_LAYER_INDEX);
        if (state.fullPathHash != _bolt.State)
        {
            return;
        }

        if (_lastProgress >= 0f && state.normalizedTime > _lastProgress)
        {
            _sampleProgress += state.normalizedTime - _lastProgress;
            _sampleTime += Time.deltaTime;
        }

        _lastProgress = state.normalizedTime;
    }
}
