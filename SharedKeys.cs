using EFT;
using EFT.InputSystem;

namespace ManualBoltReload;

/// <summary>
/// ManualReloading has keys of its own for inserting and racking. It looks for this class by name and asks it first, so
/// the names and signatures here have to stay the same.
/// </summary>
public static class SharedKeys
{
    /// <summary>Puts in one more round. Returns false if no gun is being loaded by this mod.</summary>
    public static bool Insert()
    {
        if (!ReloadHold.Active)
        {
            return false;
        }

        ReloadSession.Current?.InsertRound();
        LeverReload.Current?.InsertRound();
        return true;
    }

    /// <summary>Ends loading, or works the bolt after a shot. Returns false if there is nothing of that to do.</summary>
    public static bool Rack()
    {
        if (ReloadHold.Active)
        {
            ReloadHold.Stop(letGo: false);
            return true;
        }

        var controller = GamePlayerOwner.MyPlayer?.HandsController?.TryCast<Player.FirearmController>();
        if (controller == null || !ReloadLockPatch.NeedsBolt(controller))
        {
            return false;
        }

        var shot = BoltCycle.Current;
        if (shot == null)
        {
            return UnboltedWeapons.Intercept(controller._player, ECommand.ChamberUnload);
        }

        if (!shot.Waiting || !shot.Fired)
        {
            return false;
        }

        shot.Cycle();
        return true;
    }
}
