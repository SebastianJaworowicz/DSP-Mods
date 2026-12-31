# Changelog

## 1.0.9

- Restore Unity 2022.3 reference assemblies, fixing the runtime `TypeLoadException` when resolving `UnityEngine.Input`.
- Validate the compiled DLL's input type reference before uploading any artifacts.

## 1.0.8

- Require a complete stationary clear gesture on the same slot instead of clearing whichever slot is hovered when the key is released.
- Add same-category Ctrl-drag movement and swapping.
- Keep unassigned slots editable and refresh displayed item icons after changes.
- Capture the original slot address when opening the item picker.
- Restore defaults only for the requested categories, preserve unavailable mod item IDs, and save both sides of a swap together.
- Add regression checks and CI packaging.
