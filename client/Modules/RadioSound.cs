using Comfort.Common;
using EFT;
using EFT.UI;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Il2Cpp;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using System;

namespace pitTeam.Modules
{
    internal class RadioSound : MonoBehaviour
    {
        public RadioSound(IntPtr pointer) : base(pointer) { }

        private Task<AudioClip> radio;
        private Task<AudioClip> location;
        private Task<AudioClip> beep;
        private AudioSource radioSource;
        private AudioSource locationSource;
        private float radioCheckAt;
        private float locationCheckAt;
        private const float PlaybackCheckDelay = 0.12f;
        private readonly System.Collections.Generic.Dictionary<string, (float[] Samples, int Rate)> fallbackPcm = new();

        public void Enable()
        {
            radio ??= LoadClip("radiochat.ogg");
            location ??= LoadClip("locationping.ogg");
            beep ??= LoadClip("radiobeep.ogg");
        }

        // Unity's DownloadHandlerAudioClip is stripped in this player. Only the
        // managed file decode runs on a worker. Unity owns the clip and playback.
        [HideFromIl2Cpp]
        private async Task<AudioClip> LoadClip(string fileName)
        {
            try
            {
                string path = ResolveSoundPath(fileName);
                var pcm = await Task.Run(() => DecodeSound(path));
                MainThread.VerifyAccess();
                if (this == null) return null;

                var clip = AudioClip.Create(fileName, pcm.Samples.Length / pcm.Channels, pcm.Channels, pcm.Rate, false);
                if (clip == null || !clip.SetData(pcm.Samples, 0))
                {
                    if (clip != null) Destroy(clip);
                    throw new InvalidDataException("Unity rejected the decoded audio.");
                }
                if (pcm.Channels == 2 && OperatingSystem.IsWindows())
                    fallbackPcm[fileName] = (pcm.Samples, pcm.Rate);
                // Keep generated clips resident across EFT's end-of-loading asset cleanup.
                clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
                Logger.LogInfo($"[Ping] Loaded {fileName} ({pcm.Rate} Hz, {pcm.Channels} channels), state={clip.loadState}");
#if DEBUG
                VerifySamples(clip, pcm.Samples.Length);
#endif
                return clip;
            }
            catch (Exception ex)
            {
                Logger.LogError($"[Ping] Failed to load {fileName}: {ex}");
                return null;
            }
        }

#if DEBUG
        [HideFromIl2Cpp]
        private static void VerifySamples(AudioClip clip, int count)
        {
            try
            {
                var samples = new Il2CppStructArray<float>(count);
                if (!clip.GetData(samples, 0))
                {
                    Logger.LogInfo($"[Ping] Unable to read back {clip.name} from Unity.");
                    return;
                }
                float peak = 0f;
                foreach (float sample in samples.AsSpan()) peak = Math.Max(peak, Math.Abs(sample));
                Logger.LogInfo($"[Ping] Unity PCM {clip.name} peak={peak:F3} duration={clip.length:F2}s");
            }
            catch (Exception ex)
            {
                Logger.LogInfo($"[Ping] Sample check unavailable: {ex.Message}");
            }
        }
#endif

        [HideFromIl2Cpp]
        private static (float[] Samples, int Channels, int Rate) DecodeSound(string path)
        {
            using var reader = new NVorbis.VorbisReader(path);
            int channels = reader.Channels;
            int rate = reader.SampleRate;
            long frames = reader.TotalSamples;
            if (channels < 1 || channels > 8 || rate <= 0 || frames <= 0 || frames > rate * 60L)
                throw new InvalidDataException("Invalid ping sound format or duration.");

            float[] samples = new float[checked((int)(frames * channels))];
            int offset = 0;
            while (offset < samples.Length)
            {
                int read = reader.ReadSamples(samples, offset, samples.Length - offset);
                if (read == 0) break;
                offset += read;
            }
            if (offset == 0 || offset % channels != 0)
                throw new InvalidDataException("No complete audio frames decoded.");
            if (offset < samples.Length) Array.Resize(ref samples, offset);
            return (samples, channels, rate);
        }

        public void PlayRadioBeep() => Play(beep, pitFireTeam.pingRadioVolume.Value * 0.003f, null);

        public void PlayRadioSound(Vector3 worldPosition) =>
            Play(radio, pitFireTeam.pingRadioVolume.Value * 0.005f, worldPosition);

        public void PlayLocationSound(Vector3 worldPosition) =>
            Play(location, pitFireTeam.statusSound.Value * 0.006f, worldPosition);

        [HideFromIl2Cpp]
        private async void Play(Task<AudioClip> pending, float volume, Vector3? position)
        {
            try
            {
                if (pending == null || volume <= 0f)
                {
                    Logger.LogInfo($"[Ping] Skipped playback, initialized={pending != null} volume={volume:F2}");
                    return;
                }
                var clip = await pending;
                MainThread.VerifyAccess();
                if (this == null || clip == null) return;

                bool isLocation = pending == location;
                if (isLocation) locationCheckAt = 0f;
                else radioCheckAt = 0f;
                if (!TryPlayLocal(clip, volume, position, isLocation))
                    PlayFallback(clip, volume, position);
            }
            catch (Exception ex)
            {
                Logger.LogError($"[Ping] Playback failed: {ex}");
            }
        }

        // Local cues keep their direction without competing for EFT's pooled speech sources.
        [HideFromIl2Cpp]
        private bool TryPlayLocal(AudioClip clip, float volume, Vector3? position, bool isLocation)
        {
            ref var source = ref (isLocation ? ref locationSource : ref radioSource);
            try
            {
                if (source == null)
                {
                    var emitter = new GameObject(isLocation ? "pitFireTeam Location" : "pitFireTeam Radio");
                    emitter.transform.SetParent(transform, false);
                    source = emitter.AddComponent<AudioSource>();
                    source.playOnAwake = false;
                    source.ignoreListenerPause = true;
                    source.priority = 32;
                    source.dopplerLevel = 0f;
                    source.rolloffMode = AudioRolloffMode.Linear;
                    source.minDistance = 1f;
                    source.maxDistance = 90f;
                    if (Singleton<BetterAudio>.Instance is { } audio)
                        source.outputAudioMixerGroup = audio.MasterMixerGroup;
                }

                if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
                if (source.isPlaying) source.Stop();
                source.clip = clip;
                source.volume = Mathf.Clamp01(volume);
                source.spatialBlend = position.HasValue ? 0.7f : 0f;
                if (position.HasValue) source.transform.position = position.Value;
                source.Play();

                // The mixer can start on a later audio tick. Stopping a source in
                // the Play frame cancels that pending cue, even on a healthy device.
                float checkAt = Time.unscaledTime + PlaybackCheckDelay;
                if (isLocation) locationCheckAt = checkAt;
                else radioCheckAt = checkAt;
                Logger.LogInfo($"[Ping] Queued {clip.name} state={clip.loadState} active={source.isActiveAndEnabled} volume={volume:F2}");
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogInfo($"[Ping] Local playback unavailable: {ex.Message}");
            }
            return false;
        }

        private void Update()
        {
            if (radioCheckAt == 0f && locationCheckAt == 0f) return;
            float now = Time.unscaledTime;
            if (radioCheckAt > 0f && now >= radioCheckAt)
            {
                CheckPlayback(radioSource, now - radioCheckAt);
                radioCheckAt = 0f;
            }
            if (locationCheckAt > 0f && now >= locationCheckAt)
            {
                CheckPlayback(locationSource, now - locationCheckAt);
                locationCheckAt = 0f;
            }
        }

        [HideFromIl2Cpp]
        private void CheckPlayback(AudioSource source, float lateBy)
        {
            try
            {
                if (source == null || source.clip == null) return;
                var clip = source.clip;
                bool playing = source.isPlaying;
                float elapsed = source.time;
                Logger.LogInfo($"[Ping] Playback {clip.name} playing={playing} time={elapsed:F6}s mute={source.mute} state={clip.loadState}");
                // A stopped source can report a tiny nonzero cursor even though
                // the mixer never advanced. Do not treat that as a played cue.
                if (source.mute || playing || elapsed >= 0.01f || lateBy >= 0.35f) return;
                source.Stop();
                PlayFallback(clip, source.volume, source.spatialBlend > 0f ? source.transform.position : null);
            }
            catch (Exception ex)
            {
                Logger.LogError($"[Ping] Playback check failed: {ex}");
            }
        }

        [HideFromIl2Cpp]
        private async void PlayFallback(AudioClip clip, float volume, Vector3? position)
        {
            try
            {
                string name = clip.name;
                var settings = ItemUiContext.Instance?.SettingsManager ?? Singleton<EFT.Settings.SettingsManager>.Instance;
                if (fallbackPcm.TryGetValue(name, out var pcm) &&
                    settings?.Sound?.Settings?.OverallVolume is { } master)
                {
                    float gain = volume * Mathf.Clamp01(master.Value / 10f);
                    if (gain <= 0f || !Application.isFocused)
                    {
                        Logger.LogInfo($"[Ping] Skipped fallback master={master.Value} focused={Application.isFocused}");
                        return;
                    }
                    float pan = 0f;
                    if (position.HasValue && Camera.main is { } camera)
                    {
                        Vector3 direction = (position.Value - camera.transform.position).normalized;
                        pan = 0.7f * Vector3.Dot(camera.transform.right, direction);
                    }
                    Logger.LogInfo($"[Ping] Windows playback {name} volume={gain:F2} pan={pan:F2}");
                    bool played = await Task.Run(() => PingWaveOutput.Play(pcm.Samples, pcm.Rate, gain, pan));
                    pitFireTeam.Log.LogInfo($"[Ping] Windows playback {name} completed={played}");
                    return;
                }
                PlayUiFallback(clip, volume);
            }
            catch (Exception ex)
            {
                pitFireTeam.Log.LogError($"[Ping] Fallback failed: {ex}");
            }
        }

        [HideFromIl2Cpp]
        private static void PlayUiFallback(AudioClip clip, float volume)
        {
            // EFT owns this source. Never move or reconfigure it.
            var gui = Singleton<GUISounds>.Instance;
            if (gui != null && gui.TryPlaySound(clip, out var output, single: false, commonUiSound: false, volumeScale: volume, routeToMaster: true))
                Logger.LogInfo($"[Ping] Fallback {clip.name} active={output?.isActiveAndEnabled} mute={output?.mute} volume={output?.volume:F2}");
            else
                Logger.LogError($"[Ping] Could not start {clip.name} on either audio source.");
        }

        private void OnDestroy()
        {
            if (radioSource != null) Destroy(radioSource.gameObject);
            if (locationSource != null) Destroy(locationSource.gameObject);
            Release(radio);
            Release(location);
            Release(beep);
        }

        [HideFromIl2Cpp]
        private static void Release(Task<AudioClip> pending)
        {
            if (pending?.IsCompletedSuccessfully == true && pending.Result != null)
                Destroy(pending.Result);
        }

        private static string ResolveSoundPath(string fileName)
        {
            string dllDir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            if (string.IsNullOrEmpty(dllDir))
            {
                throw new Exception("Cannot resolve plugin directory for sound loading.");
            }

            // Prefer root next to DLL, then resources subfolder.
            string direct = Path.Combine(dllDir, fileName);
            if (File.Exists(direct)) return direct;

            string resources = Path.Combine(dllDir, "resources", fileName);
            if (File.Exists(resources)) return resources;

            throw new FileNotFoundException($"Sound file not found: {fileName}. Checked: {direct} and {resources}");
        }
    }

}
