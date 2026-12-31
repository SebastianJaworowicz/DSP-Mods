using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Configuration;
using CommonAPI.Systems;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace RebindBuildBar
{
    [HarmonyPatch]
    public static class Patches
    {
        public static UIBuildMenu buildMenu;
        public static ConfigFile customBarBind = new ConfigFile($"{Paths.ConfigPath}/RebindBuildBar/CustomBarBind.cfg", true) { SaveOnConfigSet = false };

        private static readonly SlotGesture clearGesture = new SlotGesture();
        private static readonly SlotGesture dragGesture = new SlotGesture();
        private static UIButton dragButton;
        private static int suppressedClickFrame = -1;
        private static int lastPickerFrame = -1;
        private static bool bindingsLoaded;
        private static Action<ItemProto> activePickerCallback;
        private static ItemProto[,] defaultBindings;

        private static Vector2 pickerPos = new Vector2(-300, 238);

        public static Color textColor = new Color(0.3821f, 0.8455f, 1f, 0.7843f);
        public static Color lockedTextColor = new Color(0.8f, 0, 0, 0.5f);

        public static Color normalColor = new Color(0.588f, 0.588f, 0.588f, 0.7f);
        public static Color disabledColor = new Color(0.2f, 0.15f, 0.15f, 0.7f);

        private static string _lockedText;

        public static string lockedText
        {
            get
            {
                if (string.IsNullOrEmpty(_lockedText))
                {
                    _lockedText = "LockedTipText".Translate();
                    if (_lockedText.Length < 10)
                    {
                        int len = (10 - _lockedText.Length) / 2;
                        _lockedText += new string(' ', len);
                    }
                }

                return _lockedText;
            }
        }


        [HarmonyPatch(typeof(UIBuildMenu), "_OnCreate")]
        [HarmonyPostfix]
        public static void InitResetButton(UIBuildMenu __instance)
        {
            buildMenu = __instance;
            clearGesture.Reset();
            dragGesture.Reset();
            dragButton = null;
            if (bindingsLoaded) ApplySavedBindings();

            GameObject buttonPrefab = RebindBuildBarPlugin.resources.bundle.LoadAsset<GameObject>("Assets/RebindBuildBar/UI/buildmenu-button.prefab");
            GameObject buttonGo = Object.Instantiate(buttonPrefab, __instance.childGroup.transform, false);
            ((RectTransform) buttonGo.transform).anchoredPosition = new Vector2(-300, 5);

            UIButton button = buttonGo.GetComponent<UIButton>();
            button.onClick += _ =>
            {
                bool heldCtrl = ReassignHeld();
                int category = __instance.currentCategory;
                string msg = (heldCtrl ? "ResetBuildMenuQuestion1" : "ResetBuildMenuQuestion2").Translate();
                
                UIMessageBox.Show("ResetBuildMenuQuestionTitle".Translate(), msg, "否".Translate(), "是".Translate(),
                    UIMessageBox.QUESTION,
                    null, () =>
                    {
                        if (buildMenu != __instance) return;
                        ResetCategories(heldCtrl, category);
                        __instance.SetCurrentCategory(__instance.currentCategory);
                        VFAudio.Create("ui-click-0", null, Vector3.zero, true);
                    });
            };

            __instance.randRemindTips = Array.Empty<UIRandomTip>();
        }
        

        public static void ResetBuildBarItems(bool heldCtrl)
        {
            if (buildMenu != null) ResetCategories(heldCtrl, buildMenu.currentCategory);
        }

        public static void ReloadOneCategory(int category) => ResetCategories(false, category);

        private static void ResetCategories(bool all, int category)
        {
            if (!all && !BarLayout.IsEditableCategory(category)) return;
            var protos = UIBuildMenu.protos;
            var defaults = defaultBindings;
            if (protos == null || defaults == null)
            {
                RebindBuildBarPlugin.logger.LogWarning("Cannot reset build bar before default bindings have been loaded.");
                return;
            }
            for (int c = 1; c <= BarLayout.LastCategory && c < protos.GetLength(0); c++)
            {
                if (!all && c != category) continue;
                BarLayout.RestoreCategory(protos, defaults, c);
                for (int i = 1; i <= BarLayout.LastSlot && i < protos.GetLength(1); i++) StoreBinding(c, i, protos[c, i]);
            }
            customBarBind.Save();
        }

        // Preserve the original early-game locked-category behavior. Render editable
        // slots in postfixes instead of relying on the game's slot-loop local indices.
        [HarmonyPatch(typeof(UIBuildMenu), "_OnUpdate")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> ShowLockedIconsUpdate(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            var matcher = new CodeMatcher(codes)
                .MatchForward(false, new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(Proto), nameof(Proto.ID))), new CodeMatch(OpCodes.Stloc_S), new CodeMatch(OpCodes.Ldloc_0));
            if (matcher.IsValid) matcher.MatchForward(false, new CodeMatch(OpCodes.Ldloc_3));
            if (!matcher.IsValid)
            {
                RebindBuildBarPlugin.logger.LogWarning("Locked-category patch did not match; using native category availability.");
                return codes;
            }
            matcher.Advance(1)
                .InsertAndAdvance(new CodeInstruction(OpCodes.Ldloc_2))
                .InsertAndAdvance(new CodeInstruction(OpCodes.Ldarg_0))
                .InsertAndAdvance(Transpilers.EmitDelegate<Func<bool, int, UIBuildMenu, bool>>((result, index, that) =>
                {
                    if (result) return true;
                    if (GameMain.history == null || !GameMain.history.TechUnlocked(1001) || index == 9) return false;
                    that.isAnyCategoryUnlocked = true;
                    return true;
                }));
            return matcher.InstructionEnumeration();
        }

        [HarmonyPatch(typeof(UIBuildMenu), "SetCurrentCategory")]
        [HarmonyPostfix]
        public static void RefreshCategoryPostfix(UIBuildMenu __instance) => RefreshEditableSlots(__instance);

        [HarmonyPatch(typeof(UIBuildMenu), "_OnUpdate")]
        [HarmonyPostfix]
        public static void RefreshSlotsPostfix(UIBuildMenu __instance) => RefreshEditableSlots(__instance);

        private static void RefreshEditableSlots(UIBuildMenu menu)
        {
            if (!IsEditableMenu(menu) || GameMain.history == null || menu.player == null) return;
            for (int i = 1; i <= BarLayout.LastSlot && i < menu.childButtons.Length && i < UIBuildMenu.protos.GetLength(1); i++) ButtonLogic(menu, i);
        }

        private static void ButtonLogic(UIBuildMenu menu, int i)
        {
            if (UIBuildMenu.protos[menu.currentCategory, i] != null &&
                (UIBuildMenu.protos[menu.currentCategory, i].IsEntity || UIBuildMenu.protos[menu.currentCategory, i].BuildMode == 4))
            {
                int itemId = UIBuildMenu.protos[menu.currentCategory, i].ID;
                if (GameMain.history.ItemUnlocked(itemId))
                {
                    EnableButton(menu, i, itemId);
                }
                else
                {
                    if (menu.currentCategory == 9)
                    {
                        DisableButton(menu, i);
                    }
                    else
                    {
                        GhostButton(menu, i, itemId);
                    }
                }
            }
            else
            {
                if (menu.currentCategory == 9)
                {
                    DisableButton(menu, i);
                }
                else
                {
                    GhostButton(menu, i, 0);
                }
            }
        }

        private static void GhostButton(UIBuildMenu menu, int i, int itemId)
        {
            if (menu.childButtons[i] == null) return;

            if (itemId == 0)
            {
                menu.childIcons[i].enabled = false;
                menu.childIcons[i].sprite = null;
                menu.childNumTexts[i].text = "";
                menu.childButtons[i].highlighted = false;
                menu.childButtons[i].tips.itemId = 0;
            }
            else
            {
                menu.childIcons[i].enabled = true;
                menu.childButtons[i].tips.itemId = itemId;
                menu.childButtons[i].tips.corner = 8;
                menu.childButtons[i].tips.delay = 0.2f;
                menu.childNumTexts[i].text = lockedText;
                menu.childNumTexts[i].color = lockedTextColor;
                if (UIBuildMenu.protos[menu.currentCategory, i] != null && menu.childIcons[i].sprite != UIBuildMenu.protos[menu.currentCategory, i].iconSprite)
                {
                    menu.childIcons[i].sprite = UIBuildMenu.protos[menu.currentCategory, i].iconSprite;
                }

                menu.childIcons[i].color = disabledColor;
                menu.childButtons[i].highlighted = false;
            }


            menu.childButtons[i].gameObject.SetActive(true);
            menu.childButtons[i].button.gameObject.SetActive(true);
            menu.childButtons[i].button.interactable = true;
        }

        private static void DisableButton(UIBuildMenu menu, int i)
        {
            if (menu.childButtons[i] == null) return;

            menu.childNumTexts[i].text = "";
            menu.childButtons[i].tips.itemId = 0;
            menu.childButtons[i].button.interactable = false;
            menu.childButtons[i].button.gameObject.SetActive(false);
        }


        private static void EnableButton(UIBuildMenu menu, int i, int itemId)
        {
            if (menu.childButtons[i] == null) return;

            StorageComponent package = menu.player.package;

            menu.childIcons[i].enabled = true;
            menu.childButtons[i].tips.itemId = itemId;
            menu.childButtons[i].tips.corner = 8;
            menu.childButtons[i].tips.delay = 0.2f;
            menu.childButtons[i].gameObject.SetActive(true);
            menu.childButtons[i].button.gameObject.SetActive(true);
            int num3 = package.GetItemCount(itemId);
            bool flag2 = menu.player.inhandItemId == itemId;
            if (flag2)
            {
                num3 += menu.player.inhandItemCount;
            }

            StringBuilderUtility.WriteKMG(menu.strb, 5, (long) num3, false);
            menu.childNumTexts[i].text = ((num3 > 0) ? menu.strb.ToString().Trim() : "");
            menu.childNumTexts[i].color = textColor;
            menu.childButtons[i].button.interactable = true;
            if (UIBuildMenu.protos[menu.currentCategory, i] != null && menu.childIcons[i].sprite != UIBuildMenu.protos[menu.currentCategory, i].iconSprite)
            {
                menu.childIcons[i].sprite = UIBuildMenu.protos[menu.currentCategory, i].iconSprite;
            }

            menu.childIcons[i].color = normalColor;

            menu.childTips[i].color = menu.tipTextColor;
            menu.childButtons[i].highlighted = flag2;
        }


        private static bool IsEditableMenu(UIBuildMenu menu) => menu != null && menu.childGroup != null && menu.childGroup.gameObject.activeSelf && menu.childButtons != null && BarLayout.IsEditable(UIBuildMenu.protos, menu.currentCategory, 1);

        private static ConfigEntry<int> Binding(int category, int index, ItemProto proto) => customBarBind.Bind("BuildBarBinds", (category * 100 + index).ToString(), proto?.ID ?? 0, proto == null ? "Unused" : $"Item: {proto.Name.Translate()}");

        private static void StoreBinding(int category, int index, ItemProto proto) => Binding(category, index, proto).Value = proto?.ID ?? 0;

        private static void ApplySavedBindings()
        {
            var protos = UIBuildMenu.protos;
            if (protos == null) return;
            for (int c = 1; c <= BarLayout.LastCategory && c < protos.GetLength(0); c++)
            for (int i = 1; i <= BarLayout.LastSlot && i < protos.GetLength(1); i++)
            {
                int itemId = Binding(c, i, protos[c, i]).Value;
                if (itemId == 0) protos[c, i] = null;
                else if (itemId > 0 && LDB.items.Exist(itemId)) protos[c, i] = LDB.items.Select(itemId);
                // Keep IDs of temporarily unavailable mods in the config.
            }
        }

        [HarmonyPatch(typeof(VFPreload), "InvokeOnLoadWorkEnded")]
        [HarmonyPriority(Priority.Last)]
        [HarmonyPostfix]
        public static void LoadBar()
        {
            if (UIBuildMenu.protos == null) return;
            // Capture native and mod-added defaults after database registration, before applying user overrides.
            if (!bindingsLoaded) defaultBindings = (ItemProto[,])UIBuildMenu.protos.Clone();
            ApplySavedBindings();
            bindingsLoaded = true;
            customBarBind.Save();
        }

        private static bool ReassignHeld() => CustomKeyBindSystem.GetKeyBind("ReassignBuildBar").keyValue;

        private static int ButtonSlot(UIBuildMenu menu, UIButton button)
        {
            if (!IsEditableMenu(menu) || button == null) return -1;
            for (int i = 1; i <= BarLayout.LastSlot && i < menu.childButtons.Length; i++)
                if (menu.childButtons[i] == button) return i;
            return -1;
        }

        private static int HoveredSlot(UIBuildMenu menu)
        {
            if (!IsEditableMenu(menu)) return -1;
            for (int i = 1; i <= BarLayout.LastSlot && i < menu.childButtons.Length; i++)
                if (menu.childButtons[i] != null && menu.childButtons[i].isPointerEnter) return i;
            return -1;
        }

        private static void RefreshAfterEdit(UIBuildMenu menu, int category)
        {
            customBarBind.Save();
            if (menu == buildMenu && menu.currentCategory == category) menu.SetCurrentCategory(category);
            VFAudio.Create("ui-click-0", null, Vector3.zero, true);
        }

        private static bool IsBuildBarItem(ItemProto proto) => proto != null && proto.ModelIndex != 0 && proto.CanBuild;

        private static void OpenPicker(UIBuildMenu menu, int category, int index)
        {
            if (!BarLayout.IsEditable(UIBuildMenu.protos, category, index) || lastPickerFrame == Time.frameCount) return;
            var picker = UIRoot.instance.uiGame.itemPicker;
            if (picker == null || !picker.inited || picker.active) return;
            lastPickerFrame = Time.frameCount;
            // Bind the original address even if the category changes while the picker is open.
            Action<ItemProto> callback = proto =>
            {
                activePickerCallback = null;
                if (menu != buildMenu || !IsBuildBarItem(proto) || proto.ID == 0 || !BarLayout.IsEditable(UIBuildMenu.protos, category, index)) return;
                UIBuildMenu.protos[category, index] = proto;
                StoreBinding(category, index, proto);
                RefreshAfterEdit(menu, category);
            };
            activePickerCallback = callback;
            UIItemPickerExtension.Popup(pickerPos, callback, true, IsBuildBarItem);
            if (ReferenceEquals(picker.onReturn, callback)) picker.OnTypeButtonClick(2);
        }

        // The native picker writes one prototype into each GridIndex position. Items
        // sharing a position are silently overwritten, including modded buildings.
        // Recover omitted items in free cells of this picker only; do not mutate LDB.
        [HarmonyPatch(typeof(UIItemPicker), "RefreshIcons")]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        public static void RestoreMissingPickerItems(UIItemPicker __instance, int ___currentType, uint[] ___indexArray, ItemProto[] ___protoArray)
        {
            if (activePickerCallback == null || !ReferenceEquals(__instance.onReturn, activePickerCallback)) return;
            if (___protoArray == null || ___indexArray == null || GameMain.iconSet == null) return;
            var icons = GameMain.iconSet.itemIconIndex;
            if (icons == null || LDB.items == null || LDB.items.dataArray == null) return;

            // DSP 0.10.35 RefreshIcons/TestMouseIndex expose an 8x14 grid. The
            // backing buffer contains extra entries that cannot be clicked.
            int visibleCount = Math.Min(8 * 14, Math.Min(___protoArray.Length, ___indexArray.Length));
            var candidates = new List<ItemProto>();
            foreach (var proto in LDB.items.dataArray)
            {
                if (!IsBuildBarItem(proto) || proto.GridIndex < 1101 || proto.GridIndex / 1000 != ___currentType) continue;
                if (proto.ID <= 0 || proto.ID >= icons.Length || icons[proto.ID] == 0) continue;
                candidates.Add(proto);
            }
            int remaining = PickerLayout.FillMissing(___protoArray, visibleCount, candidates, proto => proto.ID, (slot, proto) =>
            {
                ___indexArray[slot] = icons[proto.ID];
                RebindBuildBarPlugin.logger.LogDebug($"Recovered missing build picker item {proto.ID} ({proto.Name.Translate()}, GridIndex {proto.GridIndex}) in cell {slot}.");
            });
            if (remaining > 0) RebindBuildBarPlugin.logger.LogWarning($"Build picker tab {___currentType} has no free cells for {remaining} additional buildable items.");
        }

        [HarmonyPatch(typeof(UIBuildMenu), "OnChildButtonClick")]
        [HarmonyPrefix]
        public static bool OnChildClick(UIBuildMenu __instance, int index)
        {
            if (suppressedClickFrame == Time.frameCount && __instance == buildMenu) return false;
            if (!IsEditableMenu(__instance) || !BarLayout.IsEditable(UIBuildMenu.protos, __instance.currentCategory, index) || !ReassignHeld()) return true;
            OpenPicker(__instance, __instance.currentCategory, index);
            return false;
        }

        [HarmonyPatch(typeof(UIButton), "OnPointerDown")]
        [HarmonyPostfix]
        public static void BeginDrag(UIButton __instance, PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left) return;
            dragGesture.Reset();
            dragButton = null;
            var menu = buildMenu;
            int slot = ButtonSlot(menu, __instance);
            if (slot < 1 || !ReassignHeld() || !BarLayout.IsEditable(UIBuildMenu.protos, menu.currentCategory, slot) || UIBuildMenu.protos[menu.currentCategory, slot] == null) return;
            dragButton = __instance;
            dragGesture.Begin(menu.currentCategory, slot, eventData.position.x, eventData.position.y);
        }

        [HarmonyPatch(typeof(UIButton), "OnPointerUp")]
        [HarmonyPostfix]
        public static void EndDrag(UIButton __instance, PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || dragButton != __instance || !dragGesture.Active) return;
            var menu = buildMenu;
            int category = IsEditableMenu(menu) ? menu.currentCategory : -1;
            dragGesture.Observe(category, eventData.position.x, eventData.position.y, ReassignHeld());
            // PointerUp is sent to the pressed button; get the destination from the current raycast.
            var hit = eventData.pointerCurrentRaycast.gameObject;
            int target = hit == null ? -1 : ButtonSlot(menu, hit.GetComponentInParent<UIButton>());
            if (dragGesture.Moved || dragGesture.Cancelled || target != dragGesture.Slot) suppressedClickFrame = Time.frameCount;
            if (dragGesture.CanDrop(category, target) && BarLayout.TrySwap(UIBuildMenu.protos, category, dragGesture.Slot, target))
            {
                StoreBinding(category, dragGesture.Slot, UIBuildMenu.protos[category, dragGesture.Slot]);
                StoreBinding(category, target, UIBuildMenu.protos[category, target]);
                RefreshAfterEdit(menu, category);
            }
            dragGesture.Reset();
            dragButton = null;
        }

        private static void UpdateClear(UIBuildMenu menu)
        {
            var clear = CustomKeyBindSystem.GetKeyBind("ClearBuildBar");
            if (VFInput.inputing || !VFInput.inScreen || Cursor.lockState == CursorLockMode.Locked)
            {
                clearGesture.Reset();
                return;
            }
            if (clear == null || clear.defaultBind.id < 0 || clear.defaultBind.id >= VFInput.override_keys.Length) return;
            CombineKey key = VFInput.override_keys[clear.defaultBind.id].IsNull() ? clear.defaultBind.key : VFInput.override_keys[clear.defaultBind.id];
            Vector3 position = Input.mousePosition;
            if (key.GetKeyDown()) clearGesture.Begin(menu.currentCategory, HoveredSlot(menu), position.x, position.y);
            clearGesture.Observe(menu.currentCategory, position.x, position.y, true);
            if (!clear.keyValue) return;
            int slot = HoveredSlot(menu);
            if (clearGesture.IsClick(menu.currentCategory, slot) && BarLayout.IsEditable(UIBuildMenu.protos, menu.currentCategory, slot) && UIBuildMenu.protos[menu.currentCategory, slot] != null)
            {
                UIBuildMenu.protos[menu.currentCategory, slot] = null;
                StoreBinding(menu.currentCategory, slot, null);
                RefreshAfterEdit(menu, menu.currentCategory);
            }
            clearGesture.Reset();
        }

        public static void Update()
        {
            var menu = buildMenu;
            if (!IsEditableMenu(menu))
            {
                clearGesture.Reset();
                if (dragGesture.Active) dragGesture.Observe(-1, Input.mousePosition.x, Input.mousePosition.y, false);
                return;
            }
            if (dragGesture.Active)
            {
                dragGesture.Observe(menu.currentCategory, Input.mousePosition.x, Input.mousePosition.y, ReassignHeld());
                if (!Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0))
                {
                    dragGesture.Reset();
                    dragButton = null;
                }
            }
            UpdateClear(menu);
            if (!ReassignHeld() || VFInput.inputing || !VFInput.inScreen) return;
            for (int i = 1; i <= BarLayout.LastSlot; i++)
            {
                if (!Input.GetKeyDown(KeyCode.F1 + (i - 1))) continue;
                OpenPicker(menu, menu.currentCategory, i);
                return;
            }
        }
    }
}
