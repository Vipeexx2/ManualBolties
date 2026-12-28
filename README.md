# ManualBolties

A client mod for **SPT 5.0.1** that puts you in charge of bolt-action and lever-action rifles, inspired by the gun handling in *Road to Vostok*.

![Working the bolt and loading the Marlin by hand](media/showcase.gif)

## What it does

- **Work the bolt yourself.** After a shot the bolt stays as it is until you press the reload key. Switching weapons or opening the inventory doesn't do it for you.
- **Load one round per click.** Reload opens the action, each click puts in one round, and reload closes it again.
- **Lever-actions too.** The Marlin MXLR works the same way.
- **Modded rifles.** Guns are recognised by their animations, so most rifles added by other mods work. Fully custom animations may not.

Rifles that swap whole magazines, such as the DVL-10, SV-98 and T-5000, still reload normally. You only work the bolt by hand.

## Controls

| Key | Action |
|---|---|
| Reload | After a shot: work the bolt. Otherwise: open or close the action |
| Unload chamber | After a shot: work the bolt |
| Fire | While the action is open: load one round |

It uses your own key binds.

## Install

1. Download the zip from [Releases](https://github.com/Vipeexx2/ManualBolties/releases/latest).
2. Close the game and the server, then extract the zip into your SPT folder, the one with `EscapeFromTarkov.exe` in it. You should end up with `BepInEx/plugins/ManualBoltReload/ManualBoltReload.dll`.

## Settings (F12)

![The settings in the F12 menu](media/settings.png)

| Setting | Default |
|---|---|
| Enabled (load rounds by hand) | On |
| Manual Bolt After Shot | On |
| Lever-Action First Round Needs Click | On |
| Close Bolt When Full | Off |
| Smooth Lever-Action | On |
| Steady Mosin | On |

## Build

Needs the .NET 10 SDK and an SPT install that has been started at least once.

```
dotnet build -c Release -p:SptDir="C:\SPT"
```

See also: [ManualShotguns](https://github.com/Vipeexx2/ManualShotguns)

## License

[MIT](LICENSE)
