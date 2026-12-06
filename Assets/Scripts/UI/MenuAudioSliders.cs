using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

internal sealed class MenuAudioSliders
{
    private readonly (Slider slider, AudioRouting.VolumeControl volume, UnityAction<float> onChange)[] bindings;
    private bool preferencesChanged;

    internal MenuAudioSliders(Slider master, Slider music, Slider sfx)
    {
        bindings = new[]
        {
            Bind(master, AudioRouting.MasterVolume),
            Bind(music, AudioRouting.MusicVolume),
            Bind(sfx, AudioRouting.SfxVolume)
        };
        Refresh();
    }

    internal void Refresh()
    {
        foreach (var (slider, volume, _) in bindings)
        {
            bool ready = volume.Restore(out float value);
            slider.SetValueWithoutNotify(value * 100f);
            if (!ready) DisableSlider(slider, volume);
        }
    }

    internal void Save()
    {
        if (!preferencesChanged) return;
        PlayerPrefs.Save();
        preferencesChanged = false;
    }

    internal void ResetToDefaults()
    {
        foreach (var (slider, volume, _) in bindings)
        {
            if (TrySetVolume(slider, volume, 1f))
                slider.SetValueWithoutNotify(slider.maxValue);
        }

        Save();
    }

    internal void Unbind()
    {
        foreach (var (slider, _, onChange) in bindings)
        {
            if (slider != null) slider.onValueChanged.RemoveListener(onChange);
        }
    }

    private (Slider, AudioRouting.VolumeControl, UnityAction<float>) Bind(
        Slider slider, AudioRouting.VolumeControl volume)
    {
        slider.minValue = 0f;
        slider.maxValue = 100f;
        slider.wholeNumbers = true;
        UnityAction<float> onChange = percent => TrySetVolume(slider, volume, percent / 100f);
        slider.onValueChanged.AddListener(onChange);
        return (slider, volume, onChange);
    }

    private bool TrySetVolume(Slider slider, AudioRouting.VolumeControl volume, float normalizedVolume)
    {
        if (!volume.TrySet(normalizedVolume))
        {
            DisableSlider(slider, volume);
            return false;
        }

        preferencesChanged = true;
        return true;
    }

    private static void DisableSlider(Slider slider, AudioRouting.VolumeControl volume)
    {
        if (!slider.interactable) return;
        slider.interactable = false;
        Debug.LogWarning($"Could not set mixer parameter '{volume.Parameter}'. Check Exposed Parameters.", slider);
    }
}
