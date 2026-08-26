using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using System.Collections.Generic;

namespace Mimics.patches
{
    [HarmonyPatch(typeof(EnemyDirector))]
    class EnemyDirectorStartPatch
    {
        private static readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource("Mimics");
        public static HashSet<string> filterEnemies;
        private static bool setupComplete = false;
        private static ConfigFile configFile;

        public static void Initialize(ConfigFile config)
        {
            configFile = config;
            log.LogInfo("EnemyDirectorStartPatch initialized with ConfigFile.");
        }

        [HarmonyPatch("Start")]
        [HarmonyPostfix]
        public static void SetupEnemies(EnemyDirector __instance)
        {
            if (setupComplete) { return; }
            
            List<EnemySetup>[] enemies = new List<EnemySetup>[3] { __instance.enemiesDifficulty1, __instance.enemiesDifficulty2, __instance.enemiesDifficulty3 };
            filterEnemies = new HashSet<string>();

            foreach (var e in enemies)
            {
                foreach (var i in e)
                {
                    if (i.spawnObjects[0].name.Contains("Director"))
                    {
                        filterEnemies.Add(i.spawnObjects[1].name); // Hacky fix but works for now
                    }
                    else
                    {
                        filterEnemies.Add(i.spawnObjects[0].name);
                    }
                }
            }

            setupComplete = true;
            SetupEnemyConfig();
        }

        private static void SetupEnemyConfig()
        {
            log.LogInfo("Setting up enemy config...");

            foreach (string enemyName in filterEnemies)
            {
                string sanitizedName = enemyName.Replace("Enemy - ", "");
                Plugin.enemyConfigEntries[enemyName] = configFile.Bind("Enemies", enemyName, true, $"Enables/disables ability for {enemyName} to mimic player voices.");
                log.LogInfo($"Added config entry for enemy: {enemyName}");
            }
        }
    }
}
