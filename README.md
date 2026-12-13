# T-34-54 for Gunner, HEAT, PC!

**FOR TRANSPARENCY. THIS MODE IS FULLY VIBECODED**

A standalone vehicle mod by **0nE**. The T-34-54 combines a T-34-85 hull and running gear with a T-54 (1947)-style turret and 100 mm D-10T gun. It is a fictional hybrid, not a verified historical vehicle.

## Installation

1. Install MelonLoader for Gunner, HEAT, PC!
2. Open the game's `Bin` folder.
3. Copy the `Mods` folder from the mod ZIP into `Bin`, merging folders if prompted.

The installed files should be:

```text
Bin\Mods\T34_54.dll
Bin\Mods\T-34-54\t34_54
```

Keep both files in those locations. The mod is standalone and does not require the T-90 mods.

## Using the vehicle

Select **T-34-54** in the vehicle list.

- **Main gun:** 100 mm D-10T, with a 9.7-second reload before crew penalties.
- **Ammunition:** 20 APCBC, 7 APCR and 7 HE rounds by default, using the game's loadout manager.
- **Machine guns:** a coaxial 7.62 mm MG and an independently aimed 12.7 mm commander MG.
- **Commander MG controls:** select it with the normal weapon-cycle controls. Aim and fire from either its sight or the default commander view.

The vehicle uses Soviet crew voices, working suspension and animated tracks. The commander MG has an animated belt and muzzle effects; the main gun has muzzle smoke and flash.

## Notes and limitations

- The sight, ammunition performance and armor are approximations. The turret and mantlet use fitted T-54A armor, not an exact T-54 (1947) damage model.
- Some floating objects remain visible in Armor Lab's X-ray view.
- The commander MG uses the game's T-64 ammunition, feed, effects and sight as approximations of a DShKM. If the required donor components are unavailable, the gun remains cosmetic and the error is recorded in `MelonLoader\Latest.log`.
- If suitable ammunition donors are unavailable, the main gun falls back to 34 APCBC rounds. If native tracks cannot be fitted, the custom tracks use texture animation instead.

## Building from source

Build the plugin in Release mode:

```powershell
dotnet build .\T34_54.csproj --configuration Release
```

If the game is installed elsewhere, add `-p:GameDir="C:\path\to\Gunner HEAT PC\Bin"`.

To rebuild the asset bundle, open `UnityProject` with Unity **2022.3.62f2** and run **GHPC > T-34-54 > Build Windows asset bundle**.

## References

Gameplay references, not primary historical sources:

- [War Thunder Wiki: T-34-85](https://wiki.warthunder.com/unit/ussr_t_34_85_zis_53)
- [War Thunder Wiki: T-54 (1947)](https://wiki.warthunder.com/unit/ussr_t_54_1947)
- [Tankograd: T-54](https://thesovietarmourblog.blogspot.com/2017/01/t-54.html)
- [D-10 tank gun](https://en.wikipedia.org/wiki/D-10_tank_gun)
