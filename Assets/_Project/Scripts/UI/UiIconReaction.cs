using System.Collections.Generic;
using UnityEngine;

/// <summary>UIの見た目だけを一時的に拡大・揺動させ、元の姿勢を復元する。</summary>
public sealed class UiIconReaction
{
    private sealed class Entry
    {
        public Vector3 Scale;
        public Quaternion Rotation;
        public float Magnification;
        public float Angle;
        public float Duration;
        public float Elapsed;
    }

    private readonly Dictionary<RectTransform, Entry> _entries = new();
    private readonly List<RectTransform> _finished = new();

    public void Play(RectTransform target, float scale, float angle, float duration)
    {
        if (target == null) return;
        Stop(target);
        if (!target.gameObject.activeInHierarchy || duration <= 0f) return;
        _entries[target] = new Entry
        {
            Scale = target.localScale,
            Rotation = target.localRotation,
            Magnification = Mathf.Max(1f, scale),
            Angle = Mathf.Abs(angle),
            Duration = duration
        };
    }

    public void Tick(float deltaTime)
    {
        _finished.Clear();
        foreach (var pair in _entries)
        {
            RectTransform target = pair.Key;
            Entry entry = pair.Value;
            entry.Elapsed += Mathf.Max(0f, deltaTime);
            if (target == null || !target.gameObject.activeInHierarchy || entry.Elapsed >= entry.Duration)
            {
                _finished.Add(target);
                continue;
            }
            Sample(entry.Elapsed / entry.Duration, entry.Magnification, entry.Angle,
                out float factor, out float rotation);
            target.localScale = entry.Scale * factor;
            target.localRotation = entry.Rotation * Quaternion.Euler(0f, 0f, rotation);
        }
        foreach (RectTransform target in _finished) Stop(target);
    }

    public void Stop(RectTransform target)
    {
        if (ReferenceEquals(target, null) || !_entries.TryGetValue(target, out Entry entry)) return;
        if (target != null)
        {
            target.localScale = entry.Scale;
            target.localRotation = entry.Rotation;
        }
        _entries.Remove(target);
    }

    public void ResetAll()
    {
        foreach (var pair in _entries)
        {
            if (pair.Key == null) continue;
            pair.Key.localScale = pair.Value.Scale;
            pair.Key.localRotation = pair.Value.Rotation;
        }
        _entries.Clear();
        _finished.Clear();
    }

    // TMPの個別のチェック記号にも同じ曲線を利用する。位置・アンカーは変更しない。
    internal static void Sample(float time, float scale, float angle, out float factor, out float rotation)
    {
        float t = Mathf.Clamp01(time);
        float envelope = t < 0.14f
            ? Mathf.SmoothStep(0f, 1f, t / 0.14f)
            : Mathf.Pow(1f - (t - 0.14f) / 0.86f, 2f);
        factor = 1f + (Mathf.Max(1f, scale) - 1f) * envelope;
        rotation = -Mathf.Sin(t * Mathf.PI * 5f) * Mathf.Abs(angle) * envelope;
    }
}
