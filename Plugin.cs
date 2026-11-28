using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace LetItGrow
{
    [BepInPlugin(PluginGUID, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGUID = "wubarrk.letitgrow";
        public const string PluginName = "LetItGrow";
        public const string PluginVersion = "0.4.1";

        private readonly Harmony _harmony = new Harmony(PluginGUID);

        public static Plugin Instance { get; private set; }
        public static ManualLogSource Log { get; private set; }

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            ConfigManager.Init();

            _harmony.PatchAll();

            Log.LogInfo($"{PluginName} v{PluginVersion} loaded - crops and saplings answer to the config now.");
        }

        private void OnGUI()
        {
            Patches.GuiInputPatches.EnforceFreeCursor();
            Farming.ScarecrowUI.Draw();
            UI.SiloLinkUI.Draw();
            UI.InventoryPickerGUI.Draw();
        }

        private void OnDestroy()
        {
            _harmony.UnpatchSelf();
        }
    }
}
