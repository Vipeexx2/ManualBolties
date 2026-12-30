using EFT;
using EFT.InputSystem;
using EFT.InventoryLogic;
using UnityEngine;

namespace ManualBoltReload;

/// <summary>
/// The game's key for taking the magazine out does nothing on guns that are loaded round by round, so there it starts and
/// stops loading like the reload key.
/// </summary>
internal static class DetachKey
{
    private const float LateSeconds = 0.15f;

    private static readonly List<KeyCode[]> Keys = new();
    private static readonly List<KeyCode[]> ReloadKeys = new();

    private static bool _sending;
    private static bool _held;
    private static float _until;

    /// <summary>Letting go of Alt+R can count as pressing R, which would undo what the key just did.</summary>
    public static bool Swallows(ECommand command) => _held && !_sending && command == ECommand.ReloadWeapon;

    /// <summary>The key was used. Until it is let go the reload key does not count, if the two share a key.</summary>
    public static void Used()
    {
        GameKeys.Read(EGameKey.ReloadWeapon, KeyCode.R, ReloadKeys);
        GameKeys.Read(EGameKey.UnloadMagazine, KeyCode.R, Keys);
        _held = ReloadKeys.Any(reload => reload.Any(key => Input.GetKey(key) || Input.GetKeyUp(key)))
            && ReloadKeys.Any(reload => Keys.Any(detach => reload.All(key => Array.IndexOf(detach, key) >= 0)));
        _until = 0f;
    }

    public static void Tick()
    {
        if (!_held)
        {
            return;
        }

        if (GameKeys.Held(ReloadKeys))
        {
            _until = 0f;
        }
        else if (_until == 0f)
        {
            _until = Time.time + LateSeconds;
        }
        else if (Time.time > _until)
        {
            _held = false;
        }
    }

    /// <summary>Starts loading in the same way as the reload key. Returns true if the game must not see the command.</summary>
    public static bool Start(FirearmHandsInputTranslator translator)
    {
        var controller = translator._player?.HandsController?.TryCast<Player.FirearmController>();
        if (controller == null || !Loads(controller) || controller.CurrentOperation?.TryCast<Player.FirearmController.Idling>() == null)
        {
            return false;
        }

        _sending = true;
        try
        {
            translator.TranslateCommand(ECommand.ReloadWeapon); // other mods see it too
        }
        finally
        {
            _sending = false;
        }

        Used();
        return true;
    }

    /// <summary>Only while the magazine stays in the gun. One that comes out has the key for itself.</summary>
    private static bool Loads(Player.FirearmController controller)
    {
        var weapon = controller.Item;
        return Plugin.ManualLoading.Value && weapon.BoltAction && weapon.ReloadMode == Weapon.EReloadMode.InternalMagazine
            && weapon.GetCurrentMagazine() != null;
    }

    /// <summary>
    /// This key press is part of the one that takes the magazine out, such as the R of Alt+R, and there is one to take out.
    /// </summary>
    public static bool TakesMagazine(KeyCode key)
    {
        var weapon = GamePlayerOwner.MyPlayer?.HandsController?.TryCast<Player.FirearmController>()?.Item;
        if (weapon?.GetCurrentMagazine() == null || weapon.ReloadMode
            is not (Weapon.EReloadMode.ExternalMagazine or Weapon.EReloadMode.ExternalMagazineWithInternalReloadSupport))
        {
            return false;
        }

        GameKeys.Read(EGameKey.UnloadMagazine, KeyCode.R, Keys);
        return Keys.Any(keys => keys.Length > 1 && Array.IndexOf(keys, key) >= 0 && keys.All(Input.GetKey));
    }
}
