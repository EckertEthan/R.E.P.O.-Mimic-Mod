using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using BepInEx.Configuration;
using Mimics.patches;
using System.Collections.Generic;

namespace Mimics;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, "Mimics", MyPluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    internal static new ManualLogSource Logger;
    private static Harmony _harmony;

    public static ConfigEntry<float> configVoiceVolume;
    public static ConfigEntry<float> configMinDelay;
    public static ConfigEntry<float> configMaxDelay;
    public static ConfigEntry<bool> configHearYourself;
    public static ConfigEntry<bool> configFilterEnabled;
    public static Dictionary<string, ConfigEntry<bool>> enemyConfigEntries = new Dictionary<string, ConfigEntry<bool>>();
    public static ConfigEntry<int> configSamplingRate;

    private void Awake()
    {
        // Plugin startup logic
        Logger = base.Logger;
        Logger.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} is loaded!");

        // GENERAL
        configVoiceVolume = Config.Bind("General", "Volume", 0.75f, new ConfigDescription("Volume of the mimic voices.", new AcceptableValueRange<float>(0f, 1f)));
        configMinDelay = Config.Bind("General", "MinDelay", 30.0f, new ConfigDescription("Minimum time before an audio clip is recorded and played.", new AcceptableValueRange<float>(30f, 120f)));
        configMaxDelay = Config.Bind("General", "MaxDelay", 120.0f, new ConfigDescription("Maximum time before an audio clip is recorded and played.", new AcceptableValueRange<float>(60f, 240f)));
        configHearYourself = Config.Bind("General", "Hear Yourself?", true, new ConfigDescription("Turning this off will make it so you won't hear your own voice played by mimics."));
        // SAMPLING RATE
        configSamplingRate = Config.Bind("Experimental", "Sampling Rate", 48000, new ConfigDescription("Only change this value if the console gives you a warning about your microphone frequency not being supported.", new AcceptableValueRange<int>(16000, 48000)));
        // FILTER ENABLED
        configFilterEnabled = Config.Bind("Filter", "Filter Enabled?", false, "Turning this on allows you to customize which enemies can mimic voices. (Keep as 'false' if you want to allow custom enemies to mimic voices)");

        _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        _harmony.PatchAll();

        EnemyDirectorStartPatch.Initialize(this.Config);
    }
}

