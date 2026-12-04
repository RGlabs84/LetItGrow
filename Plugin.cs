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
        public const string PluginVersion = "0.5.2";

        private readonly Harmony _harmony = new Harmony(PluginGUID);

        public static Plugin Instance { get; private set; }
        public static ManualLogSource Log { get; private set; }

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            ConfigManager.Init();

            // 0.5.1 9L: LIG's words in every language (UI/LigLocalization.cs). The files are read once here; a Localization
            // that is already up gets the words now, every later language from the SetupLanguage postfix.
            LigLocalization.Setup();

            _harmony.PatchAll();

            try { if (Localization.instance != null) LigLocalization.Apply(Localization.instance, Localization.instance.GetSelectedLanguage()); }
            catch (System.Exception e) { Log.LogWarning($"LetItGrow: words not added to the running Localization ({e.Message})."); }

            Log.LogInfo($"{PluginName} v{PluginVersion} loaded - crops and saplings answer to the config now.");
        }

        // Menus schema v2 rule 8b: Esc closes our panels and never also opens the pause menu (GuiInputPatches).
        private void Update()
        {
            Patches.GuiInputPatches.CloseOnEsc();
        }

        private void OnGUI()
        {
            Patches.GuiInputPatches.EnforceFreeCursor();
            UI.GuiQueue.RunPending();    // menus schema v2 rules 10b + 11: what last pass's window callbacks asked for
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
