using FS_LevelEditor.Editor;
using FS_LevelEditor.Editor.UI;
using HarmonyLib;

namespace FS_LevelEditor
{
    // I need this path since for some reason the UIInput is causing an error in the Start() method, for fortunely that function doesn't have anything important.
    [HarmonyPatch(typeof(UIInput), "Start")]
    public static class UIInputPatch
    {
        public static bool Prefix()
        {
            return false;
        }
    }

    public static class UIInputSelectionClamp
    {
        static readonly AccessTools.FieldRef<UIInput, int> selectionStart = AccessTools.FieldRefAccess<UIInput, int>("mSelectionStart");
        static readonly AccessTools.FieldRef<UIInput, int> selectionEnd = AccessTools.FieldRefAccess<UIInput, int>("mSelectionEnd");
        static readonly AccessTools.FieldRef<UIInput, string> value = AccessTools.FieldRefAccess<UIInput, string>("mValue");

        public static void Clamp(UIInput input)
        {
            int length = string.IsNullOrEmpty(value(input)) ? 0 : value(input).Length;
            selectionStart(input) = System.Math.Clamp(selectionStart(input), 0, length);
            selectionEnd(input) = System.Math.Clamp(selectionEnd(input), 0, length);
        }
    }

    [HarmonyPatch(typeof(UIInput), nameof(UIInput.ProcessEvent))]
    public static class UIInputProcessEventClampPatch
    {
        public static void Prefix(UIInput __instance)
        {
            UIInputSelectionClamp.Clamp(__instance);
        }
    }

    [HarmonyPatch(typeof(UIInput), "Insert")]
    public static class UIInputInsertClampPatch
    {
        public static void Prefix(UIInput __instance)
        {
            UIInputSelectionClamp.Clamp(__instance);
        }
    }

    // To prevent the exit popup from appearing in the main menu if the user is exiting from the LE pause.
    // Also to prevent it when it's inside of the LE menu (level selection).
    [HarmonyPatch(typeof(MenuController), nameof(MenuController.ShowExitConfirmationPopup))]
    public static class ExitPatch
    {
        public static bool Prefix()
        {
            if (EditorController.Instance != null)
            {
                return false;
            }

            var menu = LE_MenuUIManager.Instance;
            if (menu != null && (menu.inLEMenu || menu.isInMidTransition))
                return false;

            return true;
        }
    }

    // From 0.604, MenuController.ReturnToMainMenu also calls this function, which causes an error when it's called
    // from LE when exiting to menu (since LE is running in the Menu scene and not ingame).
    // Anyways, patch that function so it ISN'T executing when in LE.
    [HarmonyPatch(typeof(InGameUIManager), nameof(InGameUIManager.CancelPlayRequestForDialogs))]
    public static class InGameUIManagerCancelDialogsMethodPatch
    {
        public static bool Prefix()
        {
            return EditorController.Instance == null;
        }
    }

    [HarmonyPatch(typeof(NavigationBarController), nameof(NavigationBarController.GetActionsList))]
    public static class NavigationBarControllerPatch
    {
        public static bool Prefix(ref List<NavigationBarController.ActionType> __result)
        {
            var toReturn = new List<NavigationBarController.ActionType>();
            if (EditorPauseMenuPatcher.patcher)
            {
                // If the patcher exists and the UI context is MainMenu, that means it's in LE and it's paused, since LE is running in Main Menu lol.
                if (MenuController.GetInstance().GetUIContext() == MenuController.UIContext.MAIN_MENU)
                {
                    toReturn.Add(NavigationBarController.ActionType.QUIT);
                    toReturn.Add(NavigationBarController.ActionType.CONFIRM);
                }
            }
            else if (LE_MenuUIManager.Instance)
            {
                if (LE_MenuUIManager.Instance.inLEMenu)
                {
                    toReturn.Add(NavigationBarController.ActionType.BACK);
                }
            }

            if (toReturn.Count > 0)
            {
                __result = toReturn;
                return false;
            }
            else
            {
                return true;
            }
        }
    }
    [HarmonyPatch(typeof(NavigationBarController), nameof(NavigationBarController.ManualButtonPressed))]
    public static class NavigationButtonPressedPatch
    {
        public static bool Prefix(NavigationBarController.ActionType _type)
        {
            switch (_type)
            {
                case NavigationBarController.ActionType.QUIT:
                    if (EditorPauseMenuPatcher.patcher)
                    {
                        // If the patcher exists and the UI context is MainMenu, that means it's in LE and it's paused, since LE is running in Main Menu lol.
                        if (MenuController.GetInstance().GetUIContext() == MenuController.UIContext.MAIN_MENU)
                        {
                            EditorUIManager.Instance.ShowExitPopup();
                            return false;
                        }
                    }
                    break;

                case NavigationBarController.ActionType.BACK:
                    if (LE_MenuUIManager.Instance)
                    {
                        if (LE_MenuUIManager.Instance.inLEMenu)
                        {
                            LE_MenuUIManager.Instance.SwitchBetweenMenuAndLEMenu();
                            return false;
                        }
                    }
                    break;
            }

            return true;
        }
    }

    // CustomInputCamera deselects the current object when you press enter, that breakes UIInputs with multi line support!
    // Patch this while we're on LE!
    [HarmonyPatch(typeof(CustomInputCamera), nameof(CustomInputCamera.CustomInput))]
    public static class CustomInputCameraPatch
    {
        public static bool Prefix()
        {
            return EditorController.Instance == null;
        }
    }
}
