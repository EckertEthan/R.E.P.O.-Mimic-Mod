using Photon.Pun;
using UnityEngine;
using System.IO;
using System;
using System.Collections;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using BepInEx.Logging;
using System.Reflection;

namespace Mimics
{
    public class Mimics : MonoBehaviour
    {
        private static readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource("Mimics");
        public PhotonView photonView;
        private PlayerVoiceChat playerVoiceChat;
        private FieldInfo voiceChatField;
        private FieldInfo recorderField;
        private int sampleRate;
        private float[] audioBuffer;
        private int bufferPosition = 0;
        public bool isRecording = false;
        private bool capturingSpeech = false;
        private string audioFolderPath;
        private int maxClipCount = 10;
        private bool fileSaved = false;
        private Dictionary<string, bool> filter;

        private void Awake()
        {
            photonView = GetComponent<PhotonView>();
            if (photonView == null)
            {
                log.LogError("PhotonView not found on Mimics.");
                return;
            }

            PlayerAvatar playerAvatar = GetComponent<PlayerAvatar>();
            if (playerAvatar == null)
            {
                log.LogError("PlayerAvatar not found on Mimics.");
                return;
            }

            voiceChatField = typeof(PlayerAvatar).GetField("voiceChat", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (voiceChatField == null)
            {
                log.LogError("Could not find 'voiceChat' field in PlayerAvatar.");
                return;
            }

            recorderField = typeof(PlayerVoiceChat).GetField("recorder", BindingFlags.NonPublic | BindingFlags.Instance);
            if (recorderField == null)
            {
                log.LogError("Could not find 'recorder' field in PlayerVoiceChat.");
                return;
            }

            sampleRate = Plugin.configSamplingRate.Value;

            if (Plugin.configFilterEnabled.Value)
            {
                filter = new Dictionary<string, bool>();
                SetEnemyFilter();
            }
            else
            {
                log.LogInfo("Filter not enabled. All enemies (custom included) will mimic voices.");
            }

            StartCoroutine(WaitForVoiceChat(playerAvatar));
        }

        private IEnumerator WaitForVoiceChat(PlayerAvatar playerAvatar)
        {
            playerVoiceChat = (PlayerVoiceChat)voiceChatField.GetValue(playerAvatar);
            while (playerVoiceChat == null)
            {
                yield return null; // Wait one frame
                playerVoiceChat = (PlayerVoiceChat)voiceChatField.GetValue(playerAvatar);
            }
                 
            log.LogInfo("PlayerVoiceChat successfully initialized.");
            if (photonView.IsMine && SemiFunc.RunIsLevel())
            {
                audioFolderPath = Path.Combine(Application.dataPath, "AudioFiles");
                Directory.CreateDirectory(audioFolderPath);
                StartCoroutine(RecordAtRandomIntervals());
            }
        }

        private IEnumerator RecordAtRandomIntervals()
        {
            while (true)
            {
                int clipCount = Directory.GetFiles(audioFolderPath, "*.wav").Length;
                if (clipCount >= maxClipCount)
                {
                    yield return ClearAudioFolderAsync().AsCoroutine();
                }

                float randomDelay = UnityEngine.Random.Range(Plugin.configMinDelay.Value, Plugin.configMaxDelay.Value);
                yield return new WaitForSeconds(randomDelay);
                StartRecording();
            }
        }

        private void StartRecording()
        {
            if (isRecording)
                return;

            audioBuffer = new float[sampleRate * 3];
            bufferPosition = 0;
            isRecording = true;
            capturingSpeech = false;
            fileSaved = false;
            log.LogInfo("Recording started.");
        }

        public void ProcessVoiceData(short[] voiceData)
        {
            if (!isRecording || !photonView.IsMine)
                return;

            bool isTalking = (bool)typeof(PlayerVoiceChat).GetField("isTalking", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(playerVoiceChat);

            if (isTalking && !capturingSpeech)
            {
                capturingSpeech = true;
                bufferPosition = 0;
                log.LogInfo("Speech detected, capturing audio.");
            }

            if (!capturingSpeech)
                return;

            int samplesToProcess = Mathf.Min(voiceData.Length, audioBuffer.Length - bufferPosition);
            for (int i = 0; i < samplesToProcess; i++)
            {
                audioBuffer[bufferPosition + i] = voiceData[i] / 32768f;
            }
            bufferPosition += samplesToProcess;

            if (bufferPosition >= audioBuffer.Length && !fileSaved)
            {
                isRecording = false;
                capturingSpeech = false;
                fileSaved = true;
                log.LogInfo("Buffer full, saving audio.");
                _ = SaveAudioToFileAsync(audioBuffer);
            }
        }

        private async Task SaveAudioToFileAsync(float[] audioData)
        {
            string filePath = Path.Combine(audioFolderPath, $"audio_{Guid.NewGuid()}.wav");
            byte[] audioBytes = ConvertFloatArrayToByteArray(audioData);

            using (var fileStream = new FileStream(filePath, FileMode.Create, FileAccess.Write))
            using (var writer = new BinaryWriter(fileStream))
            {
                WriteWavHeader(writer, audioData.Length, sampleRate);
                writer.Write(audioBytes);
            }

            log.LogInfo($"Audio saved to: {filePath}");
            await PlayRandomAudioFile();
        }

        private void WriteWavHeader(BinaryWriter writer, int sampleCount, int sampleRate)
        {
            writer.Write("RIFF".ToCharArray());
            writer.Write(36 + sampleCount * 2);
            writer.Write("WAVE".ToCharArray());
            writer.Write("fmt ".ToCharArray());
            writer.Write(16);
            writer.Write((short)1); // PCM
            writer.Write((short)1); // Mono
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2); // Byte rate
            writer.Write((short)2); // Block align
            writer.Write((short)16); // Bits per sample
            writer.Write("data".ToCharArray());
            writer.Write(sampleCount * 2);
        }

        private byte[] ConvertFloatArrayToByteArray(float[] audioData)
        {
            byte[] byteArray = new byte[audioData.Length * 2];
            for (int i = 0; i < audioData.Length; i++)
            {
                short sample = (short)(audioData[i] * 32767f);
                BitConverter.GetBytes(sample).CopyTo(byteArray, i * 2);
            }
            return byteArray;
        }

        private async Task PlayRandomAudioFile()
        {
            string[] files = Directory.GetFiles(audioFolderPath, "*.wav");
            if (files.Length == 0)
                return;

            string selectedFile = files[UnityEngine.Random.Range(0, files.Length)];
            byte[] audioBytes = await File.ReadAllBytesAsync(selectedFile);
            await SendAudioInChunksAsync(audioBytes);
        }

        private HashSet<int> sentChunks = new HashSet<int>();
        private async Task SendAudioInChunksAsync(byte[] audioData)
        {
            List<byte[]> chunks = ChunkAudioData(audioData, 8192);
            // Clear sentChunks for each new audio file to allow re-sending
            sentChunks.Clear();
            // log.LogInfo($"Sending {chunks.Count} chunks.");

            for (int i = 0; i < chunks.Count; i++)
            {
                if (!PhotonNetwork.IsConnectedAndReady)
                {
                    log.LogWarning("Photon disconnected, aborting send.");
                    return;
                }
                bool applyVoiceFilter = UnityEngine.Random.value > 0.9f; // 10% chance

                if (Plugin.configHearYourself.Value)
                {
                    photonView.RPC("ReceiveAudioChunk", RpcTarget.All, chunks[i], i, chunks.Count, applyVoiceFilter, sampleRate);
                }
                else
                {
                    photonView.RPC("ReceiveAudioChunk", RpcTarget.Others, chunks[i], i, chunks.Count, applyVoiceFilter, sampleRate);
                }

                sentChunks.Add(i);
                await Task.Delay(125); // 8 messages/second
            }
            log.LogInfo("All chunks sent.");
        }

        private List<byte[]> receivedChunks = new List<byte[]>();
        private int expectedChunkCount = 0;

        [PunRPC]
        public void ReceiveAudioChunk(byte[] chunk, int chunkIndex, int totalChunks, bool applyFilter, int senderSampleRate)
        {
            // Reset state if this is a new audio transmission
            if (chunkIndex == 0)
            {
                receivedChunks.Clear();
                expectedChunkCount = totalChunks;
                log.LogInfo($"New audio transmission started, expecting {totalChunks} chunks at {senderSampleRate} Hz.");
            }

            if (chunkIndex >= expectedChunkCount)
            {
                log.LogWarning($"Received chunk index {chunkIndex} exceeds expected {expectedChunkCount}.");
                return;
            }

            if (chunkIndex >= receivedChunks.Count)
                receivedChunks.AddRange(Enumerable.Repeat<byte[]>(null, chunkIndex - receivedChunks.Count + 1));
            receivedChunks[chunkIndex] = chunk;

            if (receivedChunks.Count >= expectedChunkCount && receivedChunks.All(c => c != null))
            {
                log.LogInfo("All chunks received, playing audio.");
                byte[] fullAudioData = CombineChunks(receivedChunks);
                PlayReceivedAudio(fullAudioData, applyFilter, senderSampleRate);
                receivedChunks.Clear();
                expectedChunkCount = 0;
                // Note: sentChunks is cleared in SendAudioInChunksAsync
            }
        }

        private byte[] CombineChunks(List<byte[]> chunks)
        {
            int totalSize = chunks.Sum(chunk => chunk.Length);
            byte[] fullAudioData = new byte[totalSize];
            int offset = 0;
            foreach (byte[] chunk in chunks)
            {
                Array.Copy(chunk, 0, fullAudioData, offset, chunk.Length);
                offset += chunk.Length;
            }
            return fullAudioData;
        }

        private void PlayReceivedAudio(byte[] audioData, bool applyVoiceFilter, int senderSampleRate)
        {
            if (applyVoiceFilter)
            {
                log.LogInfo("Expecting filter.");
            }

            float[] audioSamples = ConvertByteArrayToFloatArray(audioData, applyVoiceFilter, senderSampleRate);

            AudioClip clip = AudioClip.Create("ReceivedClip", audioSamples.Length, 1, senderSampleRate, false);
            clip.SetData(audioSamples, 0);

            foreach (var enemy in GetEnemiesList().Where(e => e != null && !e.name.Contains("Gnome")))
            {
                if (Plugin.configFilterEnabled.Value)
                {
                    string enemyBaseName = enemy.name.Replace("(Clone)", "");

                    if (!filter.TryGetValue(enemyBaseName, out bool isAllowed) || !isAllowed)
                    {
                        log.LogInfo($"Skipped {enemyBaseName}: disabled in config");
                        continue;
                    }
                }

                GameObject audioLocation = enemy.transform.Find("Enable/Controller")?.gameObject;
                if (audioLocation == null) continue;

                AudioSource source = audioLocation.GetComponent<AudioSource>() ?? audioLocation.AddComponent<AudioSource>();
                source.clip = clip;
                source.volume = Plugin.configVoiceVolume.Value;
                source.spatialBlend = 1f;
                source.dopplerLevel = 0.5f;
                source.minDistance = 1f;
                source.maxDistance = 20f;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.outputAudioMixerGroup = playerVoiceChat.mixerMicrophoneSound;
                source.Play();

                StartCoroutine(DestroyAfterDelay(source, clip.length + 0.1f));
            }
        }

        private void SetEnemyFilter()
        {
            filter.Clear();

            if (filter == null)
            {
                log.LogError("Enemy filter is null");
            }

            foreach (var entry in Plugin.enemyConfigEntries)
            {
                filter.Add($"{entry.Key}", entry.Value.Value);
            }

            log.LogInfo("Config loaded and filter set.");
        }

        private List<GameObject> GetEnemiesList()
        {
            Transform enemies = GameObject.Find("Level Generator")?.transform.Find("Enemies");
            return enemies != null ? enemies.Cast<Transform>().Select(t => t.gameObject).ToList() : new List<GameObject>();
        }

        private float[] ConvertByteArrayToFloatArray(byte[] byteArray, bool applyVoiceFilter, int senderSampleRate)
        {
            int silenceSamples = (int)(senderSampleRate * 0.5f);
            int samplesInInput = byteArray.Length / 2;
            int fadeSamples = (int)(senderSampleRate * 0.02f);

            // Initial conversion to float array
            float[] tempArray = new float[samplesInInput];
            for (int i = 0; i < samplesInInput; i++)
            {
                tempArray[i] = BitConverter.ToInt16(byteArray, i * 2) / 32768f;
            }

            tempArray = ApplyLowPassFilter(tempArray, 4500f);

            // Apply effects
            if (applyVoiceFilter)
            {
                int selectFilter = UnityEngine.Random.Range(0, 3);
                if (selectFilter == 0)
                {
                    tempArray = ApplyPitchShift(tempArray, 0.5f); // 1.5 = higher pitch, <1 = lower
                }
                if (selectFilter == 1)
                {
                    tempArray = ApplyPitchShift(tempArray, 1.2f);
                }
                if (selectFilter == 2)
                {
                    tempArray = ApplyAlienFilter(tempArray);
                }
            }

            // Create final array with silence padding
            float[] floatArray = new float[tempArray.Length + (2 * silenceSamples)];

            // Add silence at start
            for (int i = 0; i < silenceSamples; i++)
            {
                floatArray[i] = 0f;
            }

            // Add processed audio with fades
            for (int i = 0; i < tempArray.Length; i++)
            {
                float sample = tempArray[i];
                float fadeFactor = 1.0f;

                if (i < fadeSamples)
                {
                    fadeFactor = (float)i / fadeSamples;
                }
                else if (i >= tempArray.Length - fadeSamples)
                {
                    fadeFactor = (float)(tempArray.Length - i) / fadeSamples;
                }

                floatArray[i + silenceSamples] = sample * fadeFactor;
            }

            // Add silence at end
            for (int i = tempArray.Length + silenceSamples; i < floatArray.Length; i++)
            {
                floatArray[i] = 0f;
            }

            return floatArray;
        }

        private async Task ClearAudioFolderAsync()
        {
            foreach (string file in Directory.GetFiles(audioFolderPath, "*.wav"))
            {
                await Task.Run(() => File.Delete(file));
            }
            log.LogInfo("Audio folder cleared.");
        }

        private IEnumerator DestroyAfterDelay(AudioSource audioSource, float delay)
        {
            yield return new WaitForSeconds(delay);
            Destroy(audioSource);
        }

        private List<byte[]> ChunkAudioData(byte[] audioData, int chunkSize)
        {
            List<byte[]> chunks = new List<byte[]>();
            for (int i = 0; i < audioData.Length; i += chunkSize)
            {
                int size = Mathf.Min(chunkSize, audioData.Length - i);
                byte[] chunk = new byte[size];
                Array.Copy(audioData, i, chunk, 0, size);
                chunks.Add(chunk);
            }
            return chunks;
        }

        // AUDIO FILTERS
        // Pitch shift with linear interpolation
        private float[] ApplyPitchShift(float[] samples, float pitchFactor)
        {
            log.LogInfo("Pitch shift applied.");

            int newLength = (int)(samples.Length / pitchFactor);
            float[] result = new float[newLength];

            for (int i = 0; i < newLength; i++)
            {
                float srcPos = i * pitchFactor;
                int index = (int)srcPos;
                float frac = srcPos - index;

                if (index + 1 < samples.Length)
                {
                    result[i] = samples[index] * (1 - frac) + samples[index + 1] * frac;
                }
                else if (index < samples.Length)
                {
                    result[i] = samples[index];
                }
            }
            return result;
        }

        private float[] ApplyAlienFilter(float[] samples)
        {
            float[] result = new float[samples.Length];

            // Parameters for alien effect
            float vibratoFreq = 5.0f;    // Hz, speed of pitch wobble
            float vibratoDepth = 0.05f;  // How much pitch varies
            float ringFreq = 200.0f;     // Hz, metallic resonance frequency
            float ringMix = 0.3f;        // How much ring modulation to mix in

            for (int i = 0; i < samples.Length; i++)
            {
                float t = i / (float)sampleRate;

                // Calculate vibrato (pitch modulation)
                float vibrato = Mathf.Sin(2 * Mathf.PI * vibratoFreq * t) * vibratoDepth;
                float pitchShift = 1.0f + vibrato;
                float srcPos = i * pitchShift;
                int index = (int)srcPos;
                float frac = srcPos - index;

                float baseSample = 0f;
                if (index + 1 < samples.Length)
                {
                    baseSample = samples[index] * (1 - frac) + samples[index + 1] * frac;
                }
                else if (index < samples.Length)
                {
                    baseSample = samples[index];
                }

                // Add metallic ring modulation
                float ring = Mathf.Sin(2 * Mathf.PI * ringFreq * t);
                float ringSample = baseSample * ring * ringMix;

                // Mix original with ring-modulated signal
                result[i] = baseSample * (1 - ringMix) + ringSample;

                // Clamp to prevent clipping
                result[i] = Mathf.Clamp(result[i], -1f, 1f);
            }

            return result;
        }

        private float[] ApplyLowPassFilter(float[] samples, float cutoffFreq)
        {
            float[] result = new float[samples.Length];
            float rc = 1.0f / (2 * Mathf.PI * cutoffFreq);
            float dt = 1.0f / sampleRate;
            float alpha = dt / (rc + dt); // Smoothing factor

            // Forward pass
            result[0] = samples[0];
            for (int i = 1; i < samples.Length; i++)
            {
                result[i] = result[i - 1] + alpha * (samples[i] - result[i - 1]);
            }

            // Optional: Backward pass for zero-phase filtering (reduces phase distortion)
            float[] finalResult = new float[samples.Length];
            finalResult[samples.Length - 1] = result[samples.Length - 1];
            for (int i = samples.Length - 2; i >= 0; i--)
            {
                finalResult[i] = finalResult[i + 1] + alpha * (result[i] - finalResult[i + 1]);
            }

            return finalResult;
        }
    }

    public static class TaskExtensions
    {
        public static IEnumerator AsCoroutine(this Task task)
        {
            while (!task.IsCompleted) yield return null;
            if (task.Exception != null) throw task.Exception;
        }
    }
}