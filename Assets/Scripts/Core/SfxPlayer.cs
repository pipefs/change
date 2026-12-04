using UnityEngine;

/// <summary>
/// One-shot positional SFX routed through the SFX mixer group.
/// PlayClipAtPoint cannot be routed to an AudioMixerGroup, hence this helper.
/// </summary>
public static class SfxPlayer
{
    public static void PlayAtPoint(AudioClip clip, Vector3 position, float volume = 1f)
    {
        if (clip == null) return;

        GameObject host = new GameObject("SFX_" + clip.name);
        host.transform.position = position;

        AudioSource source = host.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = Mathf.Clamp01(volume);
        source.spatialBlend = 1f;
        source.playOnAwake = false;
        source.loop = false;
        source.outputAudioMixerGroup = AudioRouting.SfxGroup;
        source.Play();

        Object.Destroy(host, clip.length);
    }
}
