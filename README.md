# ManualBolties

A client mod for **SPT 5.0.1** and **SPT 4.1.7** that puts you in charge of bolt-action and lever-action rifles, inspired by the gun handling in *Road to Vostok*.

![Working the bolt and loading the Marlin by hand](media/showcase.gif)

## What it does

- **Work the bolt yourself.** After a shot the bolt stays as it is until you press the reload key. Switching weapons or opening the inventory doesn't do it for you.
- **Load one round per click.** Reload opens the action, each click puts in one round, and reload closes it again.
- **Lever-actions too.** The Marlin MXLR works the same way.
- **Revolvers.** Open the cylinder, load the rounds you want and close it yourself. In single action you also cock the hammer yourself after each shot. Works with the RSh-12 and the Chiappa Rhinos.
- **Modded rifles.** Guns are recognised by their animations, so most rifles added by other mods work. Fully custom animations may not.

Rifles that swap whole magazines, such as the DVL-10, SV-98 and T-5000, still reload normally. You only work the bolt by hand.

## Controls

| Key | Action |
|---|---|
| Reload | After a shot: work the bolt or cock the revolver. Otherwise: open or close the action |
| Unload chamber | After a shot: work the bolt or cock the revolver |
| Fire | While the action is open: load one round |
| Bolt Key (optional, set it in F12) | After a shot: work the bolt or cock the revolver. Can also be held to load |

It uses your own key binds.

## Install

1. Download the zip for your SPT version from [Releases](https://github.com/Vipeexx2/ManualBolties/releases/latest). The two are not interchangeable.
2. Close the game and the server, then extract the zip into your SPT folder, the one with `EscapeFromTarkov.exe` in it. You should end up with `BepInEx/plugins/ManualBoltReload/ManualBoltReload.dll`.

## Settings (F12)

![The settings in the F12 menu](media/settings-1.1.0.png)

| Setting | Default |
|---|---|
| Reload Overhaul - Rifles (off: only work the bolt by hand) | On |
| Reload Overhaul - Revolvers | On |
| Lever-Action First Round Needs Click | On |
| Close Bolt When Full (also closes the cylinder of a revolver) | Off |
| Manual Bolt After Shot | On |
| Manual Revolver Cocking | On |
| Manual Cocking After Empty Click | On |
| Bolt Key | Not set |
| Hold Reload Key To Load | Off |
| Hold Left Click To Load | Off |
| Ignore Extra Clicks | On |
| Click Again To Stop | Off |
| Smooth Lever-Action | On |
| Steady Mosin | On |

## Build

Needs the .NET 10 SDK and an SPT install that has been started at least once. `Spt` is 5 for SPT 5.0 and 4 for SPT 4.1.7.

```
dotnet build -c Release -p:Spt=5 -p:SptDir="C:\SPT"
dotnet build -c Release -p:Spt=4 -p:SptDir="C:\SPT 4.1.7"
```

See also: [ManualShotguns](https://github.com/Vipeexx2/ManualShotguns)

## License

[MIT](LICENSE)
