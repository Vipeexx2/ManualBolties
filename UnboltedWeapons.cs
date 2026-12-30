using AnimationSystem;
using EFT;
using EFT.InputSystem;
using EFT.InventoryLogic;
using UnityEngine;
using Controller = EFT.Player.FirearmController;

namespace ManualBoltReload;

/// <summary>
/// Weapons put away after a shot without working the bolt. The game already moved the next round into the chamber
/// when the shot was fired, so what is left is to keep the weapon from firing and to play the bolt animation on reload.
/// </summary>
internal static class UnboltedWeapons
{
    private const float BlendSeconds = 0.1f;
    private const float GiveUpSeconds = 5f;
    private const float UnlockSeconds = 0.25f;

    /// <summary>Weapon key (see <see cref="KeyOf"/>) -> the spent round still in it.</summary>
    private static readonly Dictionary<string, Ammo?> Spent = new();

    /// <summary>The ones that had their magazine taken out since, so working the bolt has to feed the next round itself.</summary>
    private static readonly HashSet<string> Unloaded = new();

    /// <summary>Weapon template id -> bolt animation progress per second in a normal shot.</summary>
    private static readonly Dictionary<string, float> NormalRate = new();

    private static BoltAnimation _bolt = null!;
    private static Controller? _controller;
    private static string _weaponKey = "";
    private static bool _playing;
    private static bool _seen;
    private static bool _ejected;
    private static bool _fed;
    private static float _elapsed;
    private static float _baseSpeed;
    private static float _lastProgress;
    private static float _sampleTime;
    private static float _sampleProgress;
    private static bool _speedMatched;
    private static float _unlockedUntil = float.MinValue;

    public static void Add(string key, Ammo? spent)
    {
        Spent[key] = spent;
        Unloaded.Remove(key);
        Plugin.LogSource.LogInfo($"Weapon {key} left unbolted.");
    }

    public static bool Any => Spent.Count > 0;

    public static void Remove(string key)
    {
        Spent.Remove(key);
        Unloaded.Remove(key);
    }

    public static bool Contains(Controller controller)
    {
        if (Spent.Count == 0 || controller._player?.IsYourPlayer != true)
        {
            return false;
        }

        var key = KeyOf(controller);
        if (!Spent.ContainsKey(key))
        {
            return false;
        }

        if (!_playing && Unloaded.Contains(key) && controller.Item.ChamberAmmoCount > 0)
        {
            Remove(key); // the game worked the bolt itself after a new magazine went in
            return false;
        }

        return true;
    }

    /// <summary>Like Contains, but with the magazine out a new one may go in.</summary>
    public static bool Locks(Controller controller) =>
        Contains(controller) && Time.time >= _unlockedUntil && (_playing || !IsUnloaded(controller));

    private static bool IsUnloaded(Controller controller) =>
        Unloaded.Count > 0 && controller.Item.GetCurrentMagazine() == null && Unloaded.Contains(KeyOf(controller));

    /// <summary>
    /// Taking the magazine out must not work the bolt. Null: nothing to do with this. True: the game must not see the
    /// command. False: the game can take the magazine out now.
    /// </summary>
    public static bool? HandleUnload(Player? player)
    {
        var controller = player?.HandsController?.TryCast<Controller>();
        var magazine = controller?.Item.GetCurrentMagazine();
        if (controller == null || magazine == null || !controller.Item.HasChambers || controller.Item.ReloadMode
            is not (Weapon.EReloadMode.ExternalMagazine or Weapon.EReloadMode.ExternalMagazineWithInternalReloadSupport))
        {
            return null;
        }

        if (BoltCycle.Uses(controller))
        {
            var cycle = BoltCycle.Current!;
            if (!cycle.Waiting || !cycle.Fired)
            {
                return true;
            }

            cycle.LeaveForMagazine();
        }

        if (!Contains(controller))
        {
            return null;
        }

        if (_playing || controller.CurrentOperation?.TryCast<Controller.Idling>() == null)
        {
            return true;
        }

        ReturnRound(controller, magazine);
        Unloaded.Add(KeyOf(controller));
        _controller = null;
        _unlockedUntil = Time.time + UnlockSeconds;
        return false;
    }

    /// <summary>The game fed the next round with the shot. As long as the bolt was not worked it is still in the magazine.</summary>
    private static void ReturnRound(Controller controller, Magazine magazine)
    {
        var chamber = controller.Item.Chambers[0];
        var round = chamber.ContainedItem?.TryCast<Ammo>();
        if (round != null && !round.IsUsed)
        {
            chamber.RemoveItem();
            if (chamber.ContainedItem != null)
            {
                return;
            }

            var top = magazine.Cartridges.Count > 0 ? magazine.Cartridges.Last : null;
            if (top != null && top.StringTemplateId == round.StringTemplateId)
            {
                top.StackObjectsCount += round.StackObjectsCount;
            }
            else
            {
                magazine.Cartridges.Add(round, false);
            }
        }

        ShowCounts(controller);
    }

    private static void ShowCounts(Controller controller)
    {
        controller.FirearmsAnimator.SetAmmoInChamber(controller.Item.ChamberAmmoCount);
        controller.FirearmsAnimator.SetAmmoOnMag(controller.Item.GetCurrentMagazineCount());
    }

    /// <summary>Feeds from whatever magazine is in now, if the first one was taken out after the shot.</summary>
    private static void FeedFromMagazine(Controller controller)
    {
        var weapon = controller.Item;
        if (!Unloaded.Remove(_weaponKey) || weapon.ChamberAmmoCount > 0)
        {
            return;
        }

        var magazine = weapon.GetCurrentMagazine();
        if (magazine != null && magazine.Count > 0 && magazine.IsAmmoCompatible(weapon.Chambers))
        {
            magazine.Cartridges.PopTo(controller._player.InventoryController, weapon.Chambers[0].CreateItemAddress());
        }
    }

    /// <summary>
    /// The id of the weapon the player really owns. In the hideout the player holds copies with new ids, made again
    /// on every visit, so look up the original in the same equipment slot.
    /// </summary>
    public static string KeyOf(Controller controller)
    {
        var weapon = controller.Item;
        var hideoutPlayer = controller._player?.TryCast<HideoutPlayer>();
        var slotId = hideoutPlayer == null ? null : weapon.Parent?.Container?.ID;
        var slots = hideoutPlayer?.OriginalInventory?.Inventory?.Equipment?.Slots;
        if (slotId != null && slots != null)
        {
            foreach (var slot in slots)
            {
                var original = slot?.ID == slotId ? slot.ContainedItem : null;
                if (original != null && original.StringTemplateId == weapon.StringTemplateId)
                {
                    return original.Id;
                }
            }
        }

        return weapon.Id;
    }

    public static void SetNormalRate(Weapon weapon, float rate) => NormalRate[weapon.StringTemplateId] = rate;

    public static Animator? UnityAnimator(Controller controller) =>
        (controller.FirearmsAnimator?.Animator as Il2CppObjectBase)?.TryCast<UnityAnimatorWrapper>()?.Animator;

    /// <summary>Returns true if the command must not reach the game.</summary>
    public static bool Intercept(Player? player, ECommand command)
    {
        if (Spent.Count == 0)
        {
            return false;
        }

        var controller = player?.HandsController?.TryCast<Controller>();
        if (controller == null || !Contains(controller))
        {
            return false;
        }

        switch (command)
        {
            case ECommand.ReloadWeapon or ECommand.QuickReloadWeapon when !_playing && IsUnloaded(controller):
                return false; // the next magazine goes in first
            case ECommand.ReloadWeapon:
            case ECommand.QuickReloadWeapon:
            case ECommand.UnloadMagazine:
            case ECommand.ChamberUnload:
                if (!_playing)
                {
                    // Starts from Tick, as soon as the weapon is fully drawn.
                    _controller = controller;
                    _weaponKey = KeyOf(controller);
                }

                return true;
            case ECommand.ToggleShooting:
                return true;
            case ECommand.CheckChamber:
            case ECommand.CheckAmmo:
            case ECommand.CheckFireMode:
            case ECommand.ExamineWeapon:
            case ECommand.FoldStock:
                return _playing;
            default:
                return false;
        }
    }

    public static void Tick()
    {
        if (ReferenceEquals(_controller, null))
        {
            return;
        }

        try
        {
            Step();
        }
        catch (Exception ex)
        {
            Plugin.LogSource.LogError($"Could not work the bolt, the weapon is ready to fire again: {ex}");
            Finish();
        }
    }

    private static void Step()
    {
        var controller = _controller;
        if (controller == null)
        {
            // Put away or gone. Counts as done only if the case was already out.
            Stop();
            return;
        }

        var idle = controller.CurrentOperation?.TryCast<Controller.Idling>() != null;
        if (!_playing)
        {
            if (idle)
            {
                Play(controller);
            }

            return;
        }

        if (!idle)
        {
            Stop();
            return;
        }

        var layer = FirearmsAnimator.HANDS_LAYER_INDEX;
        var animator = controller.FirearmsAnimator.Animator;
        var state = animator.GetCurrentAnimatorStateInfo(layer);
        _elapsed += Time.deltaTime;

        if (state.fullPathHash == _bolt.State)
        {
            _seen = true;
            MatchSpeed(controller, state.normalizedTime);
            if (!_ejected && state.normalizedTime >= _bolt.Eject)
            {
                Eject(controller);
            }

            if (!_fed && state.normalizedTime >= _bolt.Feed)
            {
                Feed(controller);
            }
        }
        else if (_seen || _elapsed > GiveUpSeconds)
        {
            Finish();
        }
    }

    private static void Play(Controller controller)
    {
        var layer = FirearmsAnimator.HANDS_LAYER_INDEX;
        var animator = UnityAnimator(controller);
        _bolt = BoltAnimation.For(controller);
        if (animator == null || !animator.HasState(layer, _bolt.State))
        {
            Finish();
            return;
        }

        FeedFromMagazine(controller);
        _playing = true;
        _seen = _ejected = _fed = false;
        _elapsed = 0f;
        _lastProgress = -1f;
        _sampleTime = _sampleProgress = 0f;
        _speedMatched = false;
        _baseSpeed = controller.FirearmsAnimator.Animator.speed;
        if (_bolt.IsLever)
        {
            // Skip the shot half. The blend time counts in lengths of the current state, the offset in the new one's.
            var length = Mathf.Max(animator.GetCurrentAnimatorStateInfo(layer).length, BlendSeconds);
            animator.CrossFade(_bolt.State, BlendSeconds / length, layer, _bolt.Start);
        }
        else
        {
            animator.CrossFadeInFixedTime(_bolt.State, BlendSeconds, layer, 0f);
        }
    }

    /// <summary>Compare the first few frames with a normal shot and correct the speed if it differs.</summary>
    private static void MatchSpeed(Controller controller, float progress)
    {
        if (_speedMatched)
        {
            return;
        }

        if (_lastProgress >= 0f && progress > _lastProgress)
        {
            _sampleProgress += progress - _lastProgress;
            _sampleTime += Time.deltaTime;
        }

        _lastProgress = progress;
        if (_sampleTime < 0.05f)
        {
            return;
        }

        _speedMatched = true;
        var rate = _sampleProgress / _sampleTime;
        if (!NormalRate.TryGetValue(controller.Item.StringTemplateId, out var normal))
        {
            Plugin.LogSource.LogInfo($"Bolt speed {rate:F2}/s, no normal shot to compare with yet.");
            return;
        }

        Plugin.LogSource.LogInfo($"Bolt speed {rate:F2}/s, normal shot {normal:F2}/s.");
        if (Mathf.Abs(normal / rate - 1f) > 0.05f)
        {
            controller.FirearmsAnimator.Animator.speed = _baseSpeed * Mathf.Clamp(normal / rate, 0.5f, 4f);
        }
    }

    private static void Reset()
    {
        if (_playing && _controller != null)
        {
            try
            {
                _controller.FirearmsAnimator.Animator.speed = _baseSpeed;
            }
            catch (Exception ex)
            {
                Plugin.LogSource.LogWarning($"Could not restore the animation speed: {ex.Message}");
            }
        }

        _controller = null;
        _playing = false;
    }

    private static void Eject(Controller controller)
    {
        _ejected = true;
        var firearms = controller.Firearms;
        firearms.DestroyPatronInWeapon(0);
        if (Spent.TryGetValue(_weaponKey, out var spent) && spent != null)
        {
            firearms.SetRoundIntoWeapon(spent, 0);
            firearms.MoveAmmoFromChamberToShellPort(true, 0);
            firearms.StartSpawnShell(controller._player.Velocity * 0.66f, 0);
        }
    }

    private static void Feed(Controller controller)
    {
        _fed = true;
        var weapon = controller.Item;
        var next = weapon.HasChambers ? weapon.Chambers[0].ContainedItem?.TryCast<Ammo>() : null;
        if (next != null)
        {
            controller.Firearms.SetRoundIntoWeapon(next, 0);
        }

        if (weapon.HasChambers)
        {
            ShowCounts(controller);
        }
    }

    /// <summary>Interrupted. If the case is still in, the bolt has to be worked again.</summary>
    private static void Stop()
    {
        if (_playing && _ejected)
        {
            Finish();
            return;
        }

        Reset();
    }

    private static void Finish()
    {
        Spent.Remove(_weaponKey);
        Unloaded.Remove(_weaponKey);
        Reset();
    }
}
