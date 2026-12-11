using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Input;
using HarmonyLib;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// Registers the settings-window hotkey and the reverse-translate hotkey as
    /// real Rewired Actions so they show up in the game's own key-binding page
    /// (Settings -> Controls -> Other) and can be rebound there.
    ///
    /// Chain (from the HANDOFF notes, matching SP2Chinese / WarThunderUI):
    ///  1. patch Rewired.InputManager_Base.Awake Prefix - UserData is already
    ///     deserialized but Rewired has not built its mapping yet;
    ///  2. UserData.AddAction(categoryId) with a temporarily pinned
    ///     actionIdCounter;
    ///  3. set _name/_descriptiveName/_userAssignable/_categoryId/_type;
    ///  4. KeyboardMap.AddActionElementMap() for the default key;
    ///  5. patch GameInputs.IsActionInMapCategory so ControlMapper lets the
    ///     actions show up under the "Other" map category.
    ///
    /// Everything is wrapped in try/catch and falls back to physical keys.
    /// </summary>
    internal static class NativeInputActions
    {
        internal const string ToggleSettings = "SimpleTranslation_ToggleSettings";
        internal const string TranslateInput = "SimpleTranslation_TranslateInput";
        internal const string NewLine = "SimpleTranslation_NewLine";
        internal const string MapCategoryName = "Other";

        private const int FirstActionId = 92001;

        private static readonly string[] ActionNames =
        {
            ToggleSettings, TranslateInput, NewLine,
        };

        private static readonly string[] Descriptions =
        {
            "SimpleTranslation: Open/Close Settings",
            "SimpleTranslation: Translate Chat Input",
            "SimpleTranslation: Insert New Line",
        };

        // KeyCode names (Rewired.KeyboardKeyCode is parsed by name at runtime).
        private static readonly string[] DefaultKeyNames = { "F8", "F7", "KeypadEnter" };

        private static bool _installed;
        private static bool _injected;
        private static bool _warnedNotInjected;

        private static Type _reInputType;
        private static MethodInfo _getPlayerMethod;
        private static MethodInfo _getButtonDownMethod;

        internal static bool Injected
        {
            get { return _injected; }
        }

        internal static void Install(Harmony harmony)
        {
            if (_installed || harmony == null)
            {
                return;
            }

            _installed = true;
            SimpleTranslationPlugin.Log?.LogInfo(
                "[NativeInput] installing Rewired actions " + string.Join(", ", ActionNames));

            try
            {
                var managerType = Type.GetType("Rewired.InputManager_Base, Rewired_Core");
                if (managerType == null)
                {
                    Diag("Rewired.InputManager_Base not found; falling back to physical keys.");
                }
                else
                {
                    var awake = managerType.GetMethod(
                        "Awake",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

                    if (awake == null)
                    {
                        Diag("InputManager_Base.Awake not found; falling back to physical keys.");
                    }
                    else
                    {
                        var prefix = typeof(NativeInputActions).GetMethod(
                            "OnInputManagerAwake",
                            BindingFlags.Static | BindingFlags.NonPublic);
                        harmony.Patch(awake, prefix: new HarmonyMethod(prefix));
                    }
                }
            }
            catch (Exception ex)
            {
                Diag("patching InputManager_Base.Awake failed: " + ex.GetType().Name);
            }

            try
            {
                var inCategory = AccessTools.Method(
                    typeof(GameInputs),
                    "IsActionInMapCategory",
                    new[] { typeof(string), typeof(string) });

                if (inCategory == null)
                {
                    Diag("GameInputs.IsActionInMapCategory not found; the actions may not show in the key page.");
                }
                else
                {
                    var prefix = typeof(NativeInputActions).GetMethod(
                        "OnIsActionInMapCategory",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    harmony.Patch(inCategory, prefix: new HarmonyMethod(prefix));
                }
            }
            catch (Exception ex)
            {
                Diag("patching IsActionInMapCategory failed: " + ex.GetType().Name);
            }
        }

        internal static bool ToggleSettingsPressed(KeyCode fallback)
        {
            return WasPressed(ToggleSettings, fallback);
        }

        internal static bool TranslateInputPressed()
        {
            if (WasPressed(TranslateInput, KeyCode.F7))
            {
                return true;
            }

            // The Rewired action can disappear when the game reloads its
            // input data (e.g. after joining a server), so also accept the
            // configured physical fallback key.
            var key = ParseKeyCode(
                SimpleTranslationPlugin.Settings != null
                    ? SimpleTranslationPlugin.Settings.ReverseHotkey.Value
                    : null);
            return key != KeyCode.None && key != KeyCode.F7 && Input.GetKeyDown(key);
        }

        internal static bool NewLinePressed()
        {
            if (WasPressed(NewLine, KeyCode.KeypadEnter))
            {
                return true;
            }

            // Physical fallback for when Rewired's action vanished (same
            // pattern as the reverse-translate hotkey).
            var key = ParseKeyCode(
                SimpleTranslationPlugin.Settings != null
                    ? SimpleTranslationPlugin.Settings.NewLineHotkey.Value
                    : null);
            return key != KeyCode.None && key != KeyCode.KeypadEnter && Input.GetKeyDown(key);
        }

        private static KeyCode ParseKeyCode(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return KeyCode.None;
            }

            try
            {
                return (KeyCode)Enum.Parse(typeof(KeyCode), name.Trim(), true);
            }
            catch
            {
                return KeyCode.None;
            }
        }

        /// <summary>
        /// True when the bound Rewired action fired this frame. Falls back to
        /// the physical key if injection failed or Rewired is not ready yet.
        /// </summary>
        internal static bool WasPressed(string actionName, KeyCode fallback)
        {
            if (_injected)
            {
                try
                {
                    if (ReInputButtonDown(actionName))
                    {
                        return true;
                    }
                }
                catch
                {
                    // fall through to the physical key
                }
            }

            return Input.GetKeyDown(fallback);
        }

        internal static void Tick()
        {
            if (_warnedNotInjected || !_installed || _injected || Time.unscaledTime < 8f)
            {
                return;
            }

            _warnedNotInjected = true;
            SimpleTranslationPlugin.Log?.LogWarning(
                "[NativeInput] the Rewired actions were not injected (Rewired's InputManager.Awake "
                + "probably ran before BepInEx loaded plugins). Physical fallback keys still work.");
        }

        private static bool ReInputButtonDown(string actionName)
        {
            var player = GetLocalPlayer();
            if (player == null)
            {
                return false;
            }

            if (_getButtonDownMethod == null)
            {
                _getButtonDownMethod = player.GetType().GetMethod(
                    "GetButtonDown", new[] { typeof(string) });
            }

            if (_getButtonDownMethod == null)
            {
                return false;
            }

            return _getButtonDownMethod.Invoke(player, new object[] { actionName }) is bool pressed
                   && pressed;
        }

        private static object GetLocalPlayer()
        {
            try
            {
                if (_reInputType == null)
                {
                    _reInputType = Type.GetType("Rewired.ReInput, Rewired_Core");
                }

                if (_reInputType == null)
                {
                    return null;
                }

                var playersProperty = _reInputType.GetProperty(
                    "players",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                var players = playersProperty?.GetValue(null);
                if (players == null)
                {
                    return null;
                }

                if (_getPlayerMethod == null)
                {
                    _getPlayerMethod = players.GetType().GetMethod(
                        "GetPlayer", new[] { typeof(int) });
                }

                return _getPlayerMethod?.Invoke(players, new object[] { 0 });
            }
            catch
            {
                return null;
            }
        }

        private static void OnInputManagerAwake(Component __instance)
        {
            try
            {
                if (!_injected && __instance != null)
                {
                    SimpleTranslationPlugin.Log?.LogInfo("[NativeInput] InputManager_Base.Awake prefix fired.");
                    RegisterInUserData(__instance);
                }
            }
            catch (Exception ex)
            {
                Diag("injecting the Rewired actions failed: " + ex.GetType().Name);
            }
        }

        private static bool OnIsActionInMapCategory(
            string mapCategoryName,
            string actionName,
            ref bool __result)
        {
            try
            {
                if (actionName != null &&
                    Array.IndexOf(ActionNames, actionName) >= 0 &&
                    string.Equals(mapCategoryName, MapCategoryName, StringComparison.OrdinalIgnoreCase))
                {
                    __result = true;
                    return false;
                }
            }
            catch
            {
                // fall through to the game's own answer
            }

            return true;
        }

        private static void RegisterInUserData(Component manager)
        {
            var userData = GetMember(manager, "userData");
            if (userData == null)
            {
                Diag("InputManager.userData is null.");
                return;
            }

            var userDataType = userData.GetType();
            var actions = GetMember(userData, "actions") as IList;
            if (actions == null)
            {
                Diag("UserData.actions is not available.");
                return;
            }

            var getActionById = userDataType.GetMethod("GetActionById", new[] { typeof(int) });
            if (getActionById != null)
            {
                try
                {
                    for (var i = 0; i < ActionNames.Length; i++)
                    {
                        if (getActionById.Invoke(userData, new object[] { FirstActionId + i }) != null)
                        {
                            _injected = true;
                            return;
                        }
                    }
                }
                catch
                {
                    // continue with injection
                }
            }

            var actionCategoryId = ResolveCategoryId(
                userDataType, userData, "GetActionCategoryId", "Other", "Default");
            var mapCategoryId = ResolveCategoryId(
                userDataType, userData, "GetMapCategoryId", "Other", "Default");

            var actionIdCounter = userDataType.GetField(
                "actionIdCounter",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var addAction = userDataType.GetMethod("AddAction", new[] { typeof(int) });

            if (actionIdCounter == null || addAction == null)
            {
                Diag("UserData is missing AddAction/actionIdCounter.");
                return;
            }

            var actionTypeEnum = Type.GetType("Rewired.InputActionType, Rewired_Core");

            for (var index = 0; index < ActionNames.Length; index++)
            {
                var actionId = FirstActionId + index;
                var before = actions.Count;
                var savedCounter = 0;
                var restored = false;

                try
                {
                    savedCounter = Convert.ToInt32(actionIdCounter.GetValue(userData));
                    actionIdCounter.SetValue(userData, actionId);
                    addAction.Invoke(userData, new object[] { actionCategoryId });
                    restored = true;
                }
                catch (Exception ex)
                {
                    Diag("UserData.AddAction failed: " + ex.GetType().Name);
                    return;
                }
                finally
                {
                    if (restored)
                    {
                        try
                        {
                            actionIdCounter.SetValue(userData, savedCounter);
                        }
                        catch
                        {
                            // ignored
                        }
                    }
                }

                if (actions.Count <= before)
                {
                    Diag("UserData.AddAction did not append an action.");
                    return;
                }

                var action = actions[actions.Count - 1];
                var actionType = action.GetType();

                var readId = GetMember(action, "_id");
                var resolvedId = readId != null ? Convert.ToInt32(readId) : actionId;

                SetField(actionType, action, "_name", ActionNames[index]);
                SetField(actionType, action, "_descriptiveName", Descriptions[index]);
                SetField(actionType, action, "_userAssignable", true);
                SetField(actionType, action, "_categoryId", actionCategoryId);

                if (actionTypeEnum != null)
                {
                    SetField(actionType, action, "_type", Enum.ToObject(actionTypeEnum, 1)); // Button
                }

                BindDefaultKeyboardKey(
                    userDataType, userData, mapCategoryId, actionCategoryId, resolvedId, DefaultKeyNames[index]);
            }

            _injected = true;
            SimpleTranslationPlugin.Log?.LogInfo(
                "[NativeInput] registered " + string.Join(", ", ActionNames)
                + " (actionCategory=" + actionCategoryId
                + ", mapCategory=" + mapCategoryId
                + "); see Settings -> Controls -> " + MapCategoryName);
        }

        private static int ResolveCategoryId(
            Type type, object userData, string getterName, string preferred, string fallback)
        {
            var getter = type.GetMethod(getterName, new[] { typeof(string) });
            if (getter == null)
            {
                return 0;
            }

            try
            {
                var id = Convert.ToInt32(getter.Invoke(userData, new object[] { preferred }));
                if (id >= 0)
                {
                    return id;
                }

                id = Convert.ToInt32(getter.Invoke(userData, new object[] { fallback }));
                return id >= 0 ? id : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static void BindDefaultKeyboardKey(
            Type userDataType, object userData, int mapCategoryId,
            int actionCategoryId, int actionId, string keyName)
        {
            try
            {
                object map = null;
                var getKeyboardMap = userDataType.GetMethod(
                    "GetKeyboardMap", new[] { typeof(int), typeof(int) });

                if (getKeyboardMap != null)
                {
                    map = getKeyboardMap.Invoke(userData, new object[] { mapCategoryId, 0 });
                }

                if (map == null)
                {
                    var keyboardMaps = GetMember(userData, "keyboardMaps") as IList;
                    if (keyboardMaps != null)
                    {
                        for (var i = 0; i < keyboardMaps.Count; i++)
                        {
                            var candidate = keyboardMaps[i];
                            var categoryId = GetMember(candidate, "categoryId");
                            if (categoryId != null && Convert.ToInt32(categoryId) == mapCategoryId)
                            {
                                map = candidate;
                                break;
                            }
                        }
                    }
                }

                if (map == null)
                {
                    Diag("no KeyboardMap for mapCategory " + mapCategoryId + "; default key not bound.");
                    return;
                }

                var mapType = map.GetType();
                var elementMaps = GetMember(map, "actionElementMaps") as IList;
                var addMap = mapType.GetMethod(
                    "AddActionElementMap",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

                if (elementMaps == null || addMap == null)
                {
                    Diag("KeyboardMap is missing AddActionElementMap/actionElementMaps.");
                    return;
                }

                var before = elementMaps.Count;
                addMap.Invoke(map, null);
                if (elementMaps.Count <= before)
                {
                    Diag("AddActionElementMap did not append an element.");
                    return;
                }

                var element = elementMaps[elementMaps.Count - 1];
                var elementType = element.GetType();

                SetField(elementType, element, "_actionCategoryId", actionCategoryId);
                SetField(elementType, element, "_actionId", actionId);
                SetField(elementType, element, "_elementIdentifierId", -1);

                var controllerElementType = Type.GetType(
                    "Rewired.ControllerElementType, Rewired_Core");
                if (controllerElementType != null)
                {
                    SetField(elementType, element, "_elementType",
                        Enum.ToObject(controllerElementType, 1)); // Button
                }

                var keyboardKeyCode = Type.GetType("Rewired.KeyboardKeyCode, Rewired_Core");
                if (keyboardKeyCode != null && !string.IsNullOrEmpty(keyName))
                {
                    // Rewired.KeyboardKeyCode numbering is NOT Unity KeyCode
                    // numbering, so parse the name instead of hard-coding a value.
                    SetField(elementType, element, "_keyboardKeyCode",
                        Enum.Parse(keyboardKeyCode, keyName, true));
                }

                var pole = Type.GetType("Rewired.Pole, Rewired_Core");
                if (pole != null)
                {
                    SetField(elementType, element, "_axisContribution",
                        Enum.ToObject(pole, 0)); // Positive
                }
            }
            catch (Exception ex)
            {
                Diag("binding the default key failed: " + ex.GetType().Name);
            }
        }

        private static object GetMember(object target, string name)
        {
            if (target == null)
            {
                return null;
            }

            var type = target.GetType();
            while (type != null)
            {
                var field = type.GetField(
                    name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null)
                {
                    return field.GetValue(target);
                }

                var property = type.GetProperty(
                    name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (property != null)
                {
                    return property.GetValue(target, null);
                }

                type = type.BaseType;
            }

            return null;
        }

        private static void SetField(Type type, object target, string name, object value)
        {
            while (type != null)
            {
                var field = type.GetField(
                    name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null)
                {
                    field.SetValue(target, value);
                    return;
                }

                type = type.BaseType;
            }
        }

        private static void Diag(string message)
        {
            SimpleTranslationPlugin.Log?.LogWarning("[NativeInput] " + message);
        }
    }
}
