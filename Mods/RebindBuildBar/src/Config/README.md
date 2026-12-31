# Rebind Build Bar

Customize the Dyson Sphere Program build bar, including unassigned slots and buildings you have not researched yet. This is an unofficial maintenance fork of RebindBuildBar by kremnev8 (limoka).

## Controls

| Action | Default shortcut |
| --- | --- |
| Assign or replace a building | Ctrl + left click on a slot, or Ctrl + F1–F10 |
| Move a building into an empty slot | Ctrl + drag and drop within the same category |
| Swap two buildings | Ctrl + drag one occupied slot onto another |
| Clear a slot | Middle-click without dragging, starting and ending on the same slot |
| Restore the displayed category | Click Reset Build Bar and confirm |
| Restore all editable categories | Ctrl + click Reset Build Bar and confirm |

The reassignment and clear shortcuts can be rebound in the game settings. Normal left-click still selects a building. Locked and empty slots remain available for editing. Buildings hidden by overlapping item-grid positions are recovered into free cells of the assignment picker when space is available. Camera rotation beginning outside the bar, moving the pointer, or changing categories does not clear a slot.

## Installation

Requires BepInEx and CommonAPI. Disable or remove the original RebindBuildBar DLL before installing this fork. Do not run both versions at the same time.

- To update an existing installation, close the game and replace only `RebindBuildBar.dll`, keeping the existing `rebindbarbundle` beside it.
- For a fresh manual installation, extract the package's `plugins` contents into `BepInEx/plugins/RebindBuildBar/`.

The existing plugin GUID and configuration format are preserved. Bindings are stored in `BepInEx/config/RebindBuildBar/CustomBarBind.cfg`. Back up this file before upgrading or resetting the bar.

## Issues and credits

Report problems in the [fork's issue tracker](https://github.com/SebastianJaworowicz/DSP-Mods/issues), including your game version, mod versions and BepInEx log.

Original mod: [kremnev8 (limoka)](https://github.com/limoka/DSP-Mods/tree/master/Mods/RebindBuildBar). Licensed under MIT.
