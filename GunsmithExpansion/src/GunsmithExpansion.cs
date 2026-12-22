[assembly: System.Reflection.AssemblyTitle("GunsmithExpansion")]
[assembly: System.Reflection.AssemblyVersion("0.8.11.0")]

namespace GunsmithExpansion
{
    // Entry point found by the game's ModLoader, which loads mods once per launch and applies the Harmony patches
    // in this assembly (Harmony ID "mod.<manifest ID>") before calling Init and OnEnable.
    public sealed class GunsmithMod : IMod
    {
        internal const string ModId = "GunsmithExpansion";
        internal const string LogPrefix = "[GunsmithExpansion] ";
        internal static string Version = "0.8.11";

        private const string ModeKey = "vanilla_replace_only";
        private static bool? startupMode;

        // Harmony runs before Init. Define the entry on first access so a saved
        // setting is available even to early directory and patch callbacks.
        private static ConfigEntry<bool> DefineSettings()
        {
            var config = ModHelper.GetConfig(ModId);
            if (config == null) return null;
            var entry = config.Get(ModeKey) as ConfigEntry<bool>;
            if (entry != null) return entry;
            entry = config.Define(ModeKey, false, "Mode",
                () => Text.Pick("只替换原版枪械", "Replace vanilla guns only"),
                () => Text.Pick("开启后仅将原版 7 把枪械、2 个打印枪身框架与电击枪替换为正侧面像素贴图（电击器保持原样），关闭全部拓展枪械与配件、林肯军火、任务、维修故障、盲盒、复装扩展、新顾客、长期合同与柜台扩容。修改后重启游戏生效。默认关闭。",
                    "When enabled, replaces only the 7 base-game firearms, 2 printed pistol frames, and the stun gun with side-view pixel sprites (leaving the tazer unchanged), and disables all expansion firearms and mods, Lincoln Arms, quests, weapon faults and repairs, blind boxes, reloading extensions, custom customers, long-term contracts, and counter expansion. Restart the game after changing. Off by default."), true);
            config.Save();
            return entry;
        }

        internal static bool VanillaReplaceOnlyMode
        {
            get
            {
                if (startupMode.HasValue) return startupMode.Value;
                try
                {
                    var setting = DefineSettings();
                    if (setting == null) return false;
                    startupMode = setting.Value;
                    return startupMode.Value;
                }
                catch (System.Exception e)
                {
                    Warn("Mode setting unavailable: " + e.Message);
                    return false;
                }
            }
        }

        public void Init(ModManifest manifest)
        {
            Version = manifest.ModVersion;
            UnityEngine.Debug.Log(LogPrefix + "v" + manifest.ModVersion + " loaded");
        }

        public void OnEnable()
        {
            DefineSettings();
            Cabinets.DefineSettings();
            AddOn2077.DefineSettings();
            StarterRecovery.DefineSettings();
            CounterCapacity.DefineSettings();
            G009UISystems.OnEnable();
            if (VanillaReplaceOnlyMode)
            {
                ModHook.OnGameLoadedLate -= ItemShapes.OnGameLoaded;
                ModHook.OnGameLoadedLate += ItemShapes.OnGameLoaded;
                return;
            }
            ModHook.OnModItemDirectoryInit -= Items.OnItemDirectoryInit;
            ModHook.OnModItemDirectoryInit += Items.OnItemDirectoryInit;
            ModHook.OnGameLoadedLate -= SaveRecord.OnGameLoaded;
            ModHook.OnGameLoadedLate += SaveRecord.OnGameLoaded;
            ModHook.OnGameLoadedLate -= Phone.OnGameLoaded;
            ModHook.OnGameLoadedLate += Phone.OnGameLoaded;
            ModHook.OnGameLoadedLate -= GameGunLevels.OnGameLoaded;
            ModHook.OnGameLoadedLate += GameGunLevels.OnGameLoaded;
            ModHook.OnGameLoadedLate -= Cabinets.OnGameLoaded;
            ModHook.OnGameLoadedLate += Cabinets.OnGameLoaded;
            ModHook.OnGameLoadedLate -= Lincoln.OnGameLoaded;
            ModHook.OnGameLoadedLate += Lincoln.OnGameLoaded;
            ModHook.OnGameLoadedLate -= LincolnGoods.Forget;
            ModHook.OnGameLoadedLate += LincolnGoods.Forget;
            ModHook.OnGameLoadedLate -= ItemShapes.OnGameLoaded;
            ModHook.OnGameLoadedLate += ItemShapes.OnGameLoaded;
            ModHook.OnGameLoadedLate -= StarterRecovery.OnGameLoaded;
            ModHook.OnGameLoadedLate += StarterRecovery.OnGameLoaded;
            ModHook.OnNetworkUpgradeUnlocked -= RetiredGunsmithService.OnUpgradeUnlocked;
            ModHook.OnNetworkUpgradeUnlocked += RetiredGunsmithService.OnUpgradeUnlocked;
            ModHook.OnNetworkUpgradeUnlocked -= ManualServiceHook.OnUpgradeUnlocked;
            ModHook.OnNetworkUpgradeUnlocked += ManualServiceHook.OnUpgradeUnlocked;
            ModHook.OnNewGameStarted -= GunsmithStartSignHook.OnNewGameStarted;
            ModHook.OnNewGameStarted += GunsmithStartSignHook.OnNewGameStarted;
            ModHook.OnNewGameStarted -= ManualStartHook.OnNewGameStarted;
            ModHook.OnNewGameStarted += ManualStartHook.OnNewGameStarted;
            ModHook.OnGameLoadedLate -= G009UISystems.OnGameLoaded;
            ModHook.OnGameLoadedLate += G009UISystems.OnGameLoaded;
            Phone.Register();
            LincolnPhone.Register();
            LincolnVisits.Register();
            LincolnShop.Register();
            Certificates.RegisterClients();
            GunsmithSign.RegisterClient();
            Reservations.Register();
            Contracts.Register();
            NewCustomers.Register();
            F5SnapshotSpec.Register();
        }

        // Called when the game quits (ModLoader.OnApplicationQuit) and when it stops the mod while it runs because of the trust list
        // (ModLoader.StopRunningMod); after its Steam guard trips the game stops the mod without calling this.
        public void OnDisable()
        {
            ModHook.OnGameLoadedLate -= G009UISystems.OnGameLoaded;
            ModHook.OnGameLoadedLate -= ItemShapes.OnGameLoaded;
            G009UISystems.OnDisable();
            Mounting.ClearSprites();
            if (VanillaReplaceOnlyMode) return;
            ReservationPickupLayout.Disable();
            ModHook.OnModItemDirectoryInit -= Items.OnItemDirectoryInit;
            ModHook.OnGameLoadedLate -= SaveRecord.OnGameLoaded;
            ModHook.OnGameLoadedLate -= Phone.OnGameLoaded;
            ModHook.OnGameLoadedLate -= GameGunLevels.OnGameLoaded;
            ModHook.OnGameLoadedLate -= Cabinets.OnGameLoaded;
            ModHook.OnGameLoadedLate -= Lincoln.OnGameLoaded;
            ModHook.OnGameLoadedLate -= LincolnGoods.Forget;
            ModHook.OnGameLoadedLate -= StarterRecovery.OnGameLoaded;
            ModHook.OnNetworkUpgradeUnlocked -= RetiredGunsmithService.OnUpgradeUnlocked;
            ModHook.OnNetworkUpgradeUnlocked -= ManualServiceHook.OnUpgradeUnlocked;
            ModHook.OnNewGameStarted -= GunsmithStartSignHook.OnNewGameStarted;
            ModHook.OnNewGameStarted -= ManualStartHook.OnNewGameStarted;
            LincolnShop.Unregister();
        }

        internal static void Log(string s)
        {
            UnityEngine.Debug.Log(LogPrefix + s);
        }

        internal static void Warn(string s)
        {
            UnityEngine.Debug.LogWarning(LogPrefix + s);
        }
    }
}
