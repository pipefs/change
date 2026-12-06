using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// Loads the project mixer without any scene reference. Missing mixer or groups
/// fall back to null, which Unity treats as the default Master output.
/// </summary>
public static class AudioRouting
{
    private const string MixerResourcePath = "Audio/Mixer";

    internal static readonly VolumeControl MasterVolume = new VolumeControl("MasterVolume");
    internal static readonly VolumeControl MusicVolume = new VolumeControl("MusicVolume");
    internal static readonly VolumeControl SfxVolume = new VolumeControl("SFXVolume");

    private static AudioMixer mixer;
    private static AudioMixerGroup musicGroup;
    private static AudioMixerGroup sfxGroup;

    public static AudioMixerGroup MusicGroup => Resolve(ref musicGroup, "Music");

    public static AudioMixerGroup SfxGroup => Resolve(ref sfxGroup, "SFX");

    private static AudioMixer Mixer
    {
        get
        {
            if (mixer == null)
                mixer = Resources.Load<AudioMixer>(MixerResourcePath);
            return mixer;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetVolumeBaselines()
    {
        MasterVolume.ResetBaseline();
        MusicVolume.ResetBaseline();
        SfxVolume.ResetBaseline();
    }

    private static AudioMixerGroup Resolve(ref AudioMixerGroup cached, string groupName)
    {
        if (cached != null) return cached;

        AudioMixer routingMixer = Mixer;
        if (routingMixer == null) return null;

        AudioMixerGroup[] groups = routingMixer.FindMatchingGroups(groupName);
        if (groups == null) return null;

        for (int i = 0; i < groups.Length; i++)
        {
            if (groups[i] == null || groups[i].name != groupName) continue;
            cached = groups[i];
            return cached;
        }

        return null;
    }

    internal sealed class VolumeControl
    {
        private const float MinimumDecibels = -80f;

        internal string Parameter { get; }
        private readonly string preferenceKey;
        private float? baselineDecibels;
        private bool muted;

        internal VolumeControl(string parameter)
        {
            Parameter = parameter;
            preferenceKey = "Audio." + parameter;
        }

        internal void ResetBaseline()
        {
            baselineDecibels = null;
            muted = false;
        }

        internal void SetMuted(bool value)
        {
            if (muted == value) return;
            muted = value;
            Restore(out _);
        }

        internal bool Restore(out float volume)
        {
            volume = Mathf.Clamp01(PlayerPrefs.GetFloat(preferenceKey, 1f));
            AudioMixer routingMixer = Mixer;
            if (routingMixer == null) return false;

            if (!baselineDecibels.HasValue)
            {
                // Start from the authored snapshot even when entering Play Mode without a domain reload.
                routingMixer.ClearFloat(Parameter);
                if (!routingMixer.GetFloat(Parameter, out float decibels)) return false;
                baselineDecibels = decibels;
            }

            return Apply(volume);
        }

        internal bool TrySet(float volume)
        {
            volume = Mathf.Clamp01(volume);
            if (!Apply(volume)) return false;
            PlayerPrefs.SetFloat(preferenceKey, volume);
            return true;
        }

        private bool Apply(float volume)
        {
            AudioMixer routingMixer = Mixer;
            if (routingMixer == null || !baselineDecibels.HasValue) return false;

            float decibels = !muted && volume > 0f
                ? Mathf.Max(MinimumDecibels, baselineDecibels.Value + 20f * Mathf.Log10(volume))
                : MinimumDecibels;
            return routingMixer.SetFloat(Parameter, decibels);
        }
    }
}
