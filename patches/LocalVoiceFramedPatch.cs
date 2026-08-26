using BepInEx.Logging;
using HarmonyLib;
using Photon.Pun;
using Photon.Voice;
using UnityEngine;

namespace Mimics.patches
{
    // Helper MonoBehaviour to manage the local Mimics reference
    public class MimicsFinder : MonoBehaviour
    {
        private static MimicsFinder instance;
        public static Mimics LocalMimics { get; set; }
        private static readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource("Mimics");

        public static void EnsureInitialized()
        {
            if (instance == null)
            {
                instance = new GameObject("MimicsFinder").AddComponent<MimicsFinder>();
                DontDestroyOnLoad(instance.gameObject);
                log.LogInfo($"MimicsFinder initialized for Player {PhotonNetwork.LocalPlayer?.ActorNumber ?? -1}");
            }
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                LocalMimics = null;
                instance = null;
                log.LogInfo("MimicsFinder destroyed, clearing cache.");
            }
        }
    }

    // Patch PlayerAvatar Awake to add Mimics and set LocalMimics for the local player
    [HarmonyPatch(typeof(PlayerAvatar), "Awake")]
    class PlayerAvatarPatch
    {
        private static readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource("Mimics");

        static void Postfix(PlayerAvatar __instance)
        {
            // Ensure Photon is ready before proceeding
            if (!PhotonNetwork.IsConnectedAndReady)
            {
                return;
            }

            // Add Mimics component if it doesn’t exist
            Mimics mimics = __instance.GetComponent<Mimics>();
            if (mimics == null)
            {
                mimics = __instance.gameObject.AddComponent<Mimics>();
                log.LogInfo($"Added Mimics component to PlayerAvatar: {__instance.name}");
            }

            // Check if this is the local player and set LocalMimics
            PhotonView view = __instance.GetComponent<PhotonView>();
            if (view != null && view.IsMine)
            {
                MimicsFinder.LocalMimics = mimics;
                log.LogInfo($"Set LocalMimics for local PlayerAvatar: {__instance.name}");
            }
        }
    }

    [HarmonyPatch(typeof(LocalVoiceFramed<short>), "PushDataAsync")]
    class LocalVoiceFramedPatch
    {
        static void Prefix(short[] buf, LocalVoiceFramed<short> __instance)
        {
            MimicsFinder.EnsureInitialized();

            if (!PhotonNetwork.IsConnectedAndReady || MimicsFinder.LocalMimics == null || MimicsFinder.LocalMimics.gameObject == null)
            {
                return;
            }

            if (MimicsFinder.LocalMimics.photonView.IsMine)
            {
                MimicsFinder.LocalMimics.ProcessVoiceData(buf);
            }
        }
    }
}