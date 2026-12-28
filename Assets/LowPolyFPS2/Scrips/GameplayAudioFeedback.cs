using System.Collections.Generic;
using UnityEngine;

public enum GameplayAudioCue
{
    Hit,
    Headshot,
    Kill,
    HeadshotKill,
    Damage,
    Death,
    Countdown,
    Fight,
    RoundWon,
    RoundLost,
    RoundDraw,
    MatchWon,
    MatchLost,
    EmptyMagazine
}

public static class GameplayAudioFeedback
{
    const int SampleRate = 44100;
    static readonly Dictionary<GameplayAudioCue, AudioClip> Clips = new Dictionary<GameplayAudioCue, AudioClip>();
    static float lastDamageTime = -10f;

    public static void Play(GameplayAudioCue cue, float volume = 1f)
    {
        if (cue == GameplayAudioCue.Damage)
        {
            if (Time.unscaledTime - lastDamageTime < 0.08f)
                return;

            lastDamageTime = Time.unscaledTime;
        }

        AudioClip clip = GetClip(cue);
        if (clip == null)
            return;

        GameObject audioObject = new GameObject($"UIAudio_{cue}");
        AudioSource source = audioObject.AddComponent<AudioSource>();
        source.clip = clip;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.dopplerLevel = 0f;
        source.volume = Mathf.Clamp01(volume);
        source.ignoreListenerPause = true;
        source.Play();
        Object.Destroy(audioObject, clip.length + 0.1f);
    }

    static AudioClip GetClip(GameplayAudioCue cue)
    {
        if (Clips.TryGetValue(cue, out AudioClip clip) && clip != null)
            return clip;

        clip = CreateClip(cue);
        Clips[cue] = clip;
        return clip;
    }

    static AudioClip CreateClip(GameplayAudioCue cue)
    {
        switch (cue)
        {
            case GameplayAudioCue.Hit:
                return CreateTone("HitConfirm", 0.085f, 940f, 1260f, 0.32f);
            case GameplayAudioCue.Headshot:
                return CreateTone("HeadshotConfirm", 0.12f, 1450f, 2050f, 0.36f);
            case GameplayAudioCue.Kill:
                return CreateSequence("KillConfirm", new[] { 760f, 1120f }, 0.075f, 0.045f);
            case GameplayAudioCue.HeadshotKill:
                return CreateSequence("HeadshotKillConfirm", new[] { 1380f, 1960f, 980f }, 0.06f, 0.025f);
            case GameplayAudioCue.Damage:
                return CreateNoisePulse("DamageWarning", 0.16f, 95f, 0.32f);
            case GameplayAudioCue.Death:
                return CreateTone("DeathCue", 0.48f, 210f, 70f, 0.36f);
            case GameplayAudioCue.Countdown:
                return CreateTone("Countdown", 0.11f, 620f, 620f, 0.24f);
            case GameplayAudioCue.Fight:
                return CreateSequence("Fight", new[] { 620f, 900f, 1280f }, 0.065f, 0.03f);
            case GameplayAudioCue.RoundWon:
                return CreateSequence("RoundWon", new[] { 620f, 820f }, 0.1f, 0.045f);
            case GameplayAudioCue.RoundLost:
                return CreateSequence("RoundLost", new[] { 360f, 250f }, 0.13f, 0.05f);
            case GameplayAudioCue.RoundDraw:
                return CreateSequence("RoundDraw", new[] { 430f, 430f }, 0.1f, 0.06f);
            case GameplayAudioCue.MatchWon:
                return CreateSequence("MatchWon", new[] { 520f, 690f, 920f }, 0.12f, 0.05f);
            case GameplayAudioCue.EmptyMagazine:
                return CreateNoisePulse("EmptyMagazine", 0.055f, 1450f, 0.22f);
            default:
                return CreateSequence("MatchLost", new[] { 330f, 250f, 180f }, 0.14f, 0.05f);
        }
    }

    static AudioClip CreateTone(string name, float duration, float startFrequency, float endFrequency, float amplitude)
    {
        int sampleCount = Mathf.Max(1, Mathf.RoundToInt(duration * SampleRate));
        float[] samples = new float[sampleCount];
        float phase = 0f;

        for (int i = 0; i < sampleCount; i++)
        {
            float progress = i / (float)Mathf.Max(1, sampleCount - 1);
            float frequency = Mathf.Lerp(startFrequency, endFrequency, progress);
            phase += 2f * Mathf.PI * frequency / SampleRate;
            float envelope = Mathf.Sin(Mathf.PI * progress) * Mathf.Exp(-2.2f * progress);
            samples[i] = Mathf.Sin(phase) * envelope * amplitude;
        }

        return BuildClip(name, samples);
    }

    static AudioClip CreateSequence(string name, float[] frequencies, float toneDuration, float gapDuration)
    {
        int toneSamples = Mathf.Max(1, Mathf.RoundToInt(toneDuration * SampleRate));
        int gapSamples = Mathf.Max(0, Mathf.RoundToInt(gapDuration * SampleRate));
        float[] samples = new float[(toneSamples + gapSamples) * frequencies.Length];

        for (int toneIndex = 0; toneIndex < frequencies.Length; toneIndex++)
        {
            int start = toneIndex * (toneSamples + gapSamples);
            float phase = 0f;
            for (int i = 0; i < toneSamples; i++)
            {
                float progress = i / (float)Mathf.Max(1, toneSamples - 1);
                float envelope = Mathf.Sin(Mathf.PI * progress) * 0.28f;
                phase += 2f * Mathf.PI * frequencies[toneIndex] / SampleRate;
                samples[start + i] = Mathf.Sin(phase) * envelope;
            }
        }

        return BuildClip(name, samples);
    }

    static AudioClip CreateNoisePulse(string name, float duration, float frequency, float amplitude)
    {
        int sampleCount = Mathf.Max(1, Mathf.RoundToInt(duration * SampleRate));
        float[] samples = new float[sampleCount];
        uint randomState = 0x51F15EEDu;
        float phase = 0f;

        for (int i = 0; i < sampleCount; i++)
        {
            float progress = i / (float)Mathf.Max(1, sampleCount - 1);
            randomState = randomState * 1664525u + 1013904223u;
            float noise = ((randomState >> 8) / 16777215f) * 2f - 1f;
            phase += 2f * Mathf.PI * frequency / SampleRate;
            float envelope = Mathf.Sin(Mathf.PI * progress) * Mathf.Exp(-2.8f * progress);
            samples[i] = (Mathf.Sin(phase) * 0.7f + noise * 0.3f) * envelope * amplitude;
        }

        return BuildClip(name, samples);
    }

    static AudioClip BuildClip(string name, float[] samples)
    {
        AudioClip clip = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
