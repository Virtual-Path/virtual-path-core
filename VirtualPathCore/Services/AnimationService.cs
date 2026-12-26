using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;

namespace VirtualPathCore.Services;

/// <summary>Transform channel animated by a track.</summary>
public enum AnimationChannel
{
    Position,
    Rotation,
    Scale
}

/// <summary>Interpolation curve used from a keyframe to the next one.</summary>
public enum EasingMode
{
    Linear,
    EaseIn,
    EaseOut,
    EaseInOut,
    Step
}

public class AnimationService
{
    private const double TimeEpsilon = 0.001;

    private readonly Dictionary<SceneObject, List<Keyframe>> _keyframes = new();
    // Serializes keyframe edits (UI thread) with playback evaluation and batching checks (render thread, via
    // SimpleDrawingService.Update -> animation.Update and SceneService.IsAnimatedOrDescendant).
    private readonly object _gate = new();
    private bool _isPlaying;
    private double _currentTime;
    private double _maxTime;

    public bool IsPlaying => _isPlaying;
    public double CurrentTime => _currentTime;
    public double MaxTime => _maxTime;

    /// <summary>Keyframes grouped by scene object, for persistence and tooling (live dictionary; UI thread only).</summary>
    public IReadOnlyDictionary<SceneObject, List<Keyframe>> Keyframes => _keyframes;

    /// <summary>Thread-safe check used by the render thread: true when <paramref name="obj"/> has any keyframe.</summary>
    public bool IsAnimated(SceneObject obj)
    {
        lock (_gate)
            return _keyframes.TryGetValue(obj, out var list) && list.Count > 0;
    }

    /// <summary>Add or replace a keyframe that keys all three transform channels.</summary>
    public void AddKeyframe(SceneObject obj, double time, Vector3D<float> position, Quaternion<float> rotation, Vector3D<float> scale, EasingMode easing = EasingMode.Linear)
        => AddOrUpdate(obj, time, position, rotation, scale, easing, true, true, true, mergeChannels: false);

    /// <summary>
    /// Add a keyframe on a single channel track. If a keyframe already exists at
    /// <paramref name="time"/> its other channels are preserved.
    /// </summary>
    public void AddChannelKeyframe(SceneObject obj, AnimationChannel channel, double time, Vector3D<float> position, Quaternion<float> rotation, Vector3D<float> scale, EasingMode easing = EasingMode.Linear)
        => AddOrUpdate(obj, time, position, rotation, scale, easing,
            channel == AnimationChannel.Position,
            channel == AnimationChannel.Rotation,
            channel == AnimationChannel.Scale,
            mergeChannels: true);

    /// <summary>Restore a persisted keyframe with explicit channel flags.</summary>
    public void RestoreKeyframe(SceneObject obj, double time, Vector3D<float> position, Quaternion<float> rotation, Vector3D<float> scale, EasingMode easing, bool hasPosition, bool hasRotation, bool hasScale)
        => AddOrUpdate(obj, time, position, rotation, scale, easing, hasPosition, hasRotation, hasScale, mergeChannels: false);

    private void AddOrUpdate(SceneObject obj, double time, Vector3D<float> position, Quaternion<float> rotation, Vector3D<float> scale,
        EasingMode easing, bool hasPosition, bool hasRotation, bool hasScale, bool mergeChannels)
    {
        lock (_gate)
        {
            if (time < 0)
                time = 0;

            if (!_keyframes.TryGetValue(obj, out var list))
            {
                list = new List<Keyframe>();
                _keyframes[obj] = list;
            }

            var existing = list.FirstOrDefault(k => Math.Abs(k.Time - time) < TimeEpsilon);
            if (existing != null)
            {
                if (mergeChannels)
                {
                    if (hasPosition) { existing.Position = position; existing.HasPosition = true; }
                    if (hasRotation) { existing.Rotation = rotation; existing.HasRotation = true; }
                    if (hasScale) { existing.Scale = scale; existing.HasScale = true; }
                }
                else
                {
                    existing.Position = position;
                    existing.Rotation = rotation;
                    existing.Scale = scale;
                    existing.HasPosition = hasPosition;
                    existing.HasRotation = hasRotation;
                    existing.HasScale = hasScale;
                }
                existing.Easing = easing;
            }
            else
            {
                list.Add(new Keyframe(time, position, rotation, scale, easing, hasPosition, hasRotation, hasScale));
                list.Sort((a, b) => a.Time.CompareTo(b.Time));
            }

            if (time > _maxTime)
                _maxTime = time;
        }
    }

    public void ClearKeyframes(SceneObject obj)
    {
        lock (_gate)
        {
            if (_keyframes.Remove(obj))
                RecomputeMaxTime();
        }
    }

    public IReadOnlyList<Keyframe> GetKeyframes(SceneObject? obj)
    {
        lock (_gate)
        {
            if (obj != null && _keyframes.TryGetValue(obj, out var list))
                return list.ToArray();
            return Array.Empty<Keyframe>();
        }
    }

    /// <summary>Sorted keyframe times present on a single channel track.</summary>
    public double[] GetChannelKeyframes(SceneObject? obj, AnimationChannel channel)
    {
        lock (_gate)
        {
            if (obj == null || !_keyframes.TryGetValue(obj, out var list))
                return Array.Empty<double>();
            return list.Where(k => k.HasChannel(channel)).Select(k => k.Time).ToArray();
        }
    }

    /// <summary>Remove the keyframe at <paramref name="time"/> (all of its channels).</summary>
    public void RemoveKeyframe(SceneObject obj, double time)
    {
        lock (_gate)
        {
            if (!_keyframes.TryGetValue(obj, out var list))
                return;
            list.RemoveAll(k => Math.Abs(k.Time - time) < TimeEpsilon);
            if (list.Count == 0)
                _keyframes.Remove(obj);
            RecomputeMaxTime();
        }
    }

    /// <summary>
    /// Move the keyframe at <paramref name="oldTime"/> to <paramref name="newTime"/>.
    /// When another keyframe already sits at the target time the moved channels are
    /// merged into it (moved values win). Returns true when the keyframe changed.
    /// </summary>
    public bool MoveKeyframe(SceneObject obj, double oldTime, double newTime)
    {
        lock (_gate)
        {
            if (!_keyframes.TryGetValue(obj, out var list))
                return false;
            var frame = list.FirstOrDefault(k => Math.Abs(k.Time - oldTime) < TimeEpsilon);
            if (frame == null)
                return false;

            newTime = Math.Max(0, newTime);
            if (Math.Abs(newTime - frame.Time) < TimeEpsilon)
                return false;

            var target = list.FirstOrDefault(k => Math.Abs(k.Time - newTime) < TimeEpsilon);
            if (target != null)
            {
                if (frame.HasPosition) { target.Position = frame.Position; target.HasPosition = true; }
                if (frame.HasRotation) { target.Rotation = frame.Rotation; target.HasRotation = true; }
                if (frame.HasScale) { target.Scale = frame.Scale; target.HasScale = true; }
                target.Easing = frame.Easing;
                list.Remove(frame);
            }
            else
            {
                frame.Time = newTime;
                list.Sort((a, b) => a.Time.CompareTo(b.Time));
            }

            RecomputeMaxTime();
            return true;
        }
    }

    /// <summary>Change the easing curve of the keyframe at <paramref name="time"/>.</summary>
    public bool SetKeyframeEasing(SceneObject obj, double time, EasingMode easing)
    {
        lock (_gate)
        {
            if (!_keyframes.TryGetValue(obj, out var list))
                return false;
            var frame = list.FirstOrDefault(k => Math.Abs(k.Time - time) < TimeEpsilon);
            if (frame == null)
                return false;
            frame.Easing = easing;
            return true;
        }
    }

    /// <summary>Jump to a time and apply the interpolated pose immediately.</summary>
    public void Seek(double time)
    {
        lock (_gate)
        {
            _currentTime = Math.Max(0, time);
            ApplyCurrentTime();
        }
    }

    /// <summary>Evaluate an easing curve for a normalised segment time in [0, 1].</summary>
    public static float ApplyEasing(EasingMode easing, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return easing switch
        {
            EasingMode.EaseIn => t * t,
            EasingMode.EaseOut => 1f - (1f - t) * (1f - t),
            EasingMode.EaseInOut => t * t * (3f - 2f * t),
            EasingMode.Step => 0f,
            _ => t
        };
    }

    private void ApplyCurrentTime()
    {
        foreach (var kvp in _keyframes)
        {
            var obj = kvp.Key;
            var frames = kvp.Value;
            if (frames.Count == 0) continue;

            ApplyChannel(obj, frames, AnimationChannel.Position, _currentTime);
            ApplyChannel(obj, frames, AnimationChannel.Rotation, _currentTime);
            ApplyChannel(obj, frames, AnimationChannel.Scale, _currentTime);
        }
    }

    private static void ApplyChannel(SceneObject obj, List<Keyframe> frames, AnimationChannel channel, double time)
    {
        Keyframe? prev = null;
        Keyframe? next = null;

        foreach (var frame in frames)
        {
            if (!frame.HasChannel(channel)) continue;
            if (frame.Time <= time)
                prev = frame;
            else
            {
                next = frame;
                break;
            }
        }

        if (prev == null) return;

        float t = 0f;
        if (next != null)
        {
            double span = next.Time - prev.Time;
            float raw = span > 1e-9 ? (float)((time - prev.Time) / span) : 1f;
            t = ApplyEasing(prev.Easing, raw);
        }

        switch (channel)
        {
            case AnimationChannel.Position:
                obj.Transform.Position = next != null ? Lerp(prev.Position, next.Position, t) : prev.Position;
                break;
            case AnimationChannel.Rotation:
                obj.Transform.Rotation = next != null ? Slerp(prev.Rotation, next.Rotation, t) : prev.Rotation;
                break;
            case AnimationChannel.Scale:
                obj.Transform.Scale = next != null ? Lerp(prev.Scale, next.Scale, t) : prev.Scale;
                break;
        }
    }

    public void RemoveKeyframes(SceneObject obj)
    {
        lock (_gate)
        {
            _keyframes.Remove(obj);
            RecomputeMaxTime();
        }
    }

    private void RecomputeMaxTime()
        => _maxTime = _keyframes.Count == 0 ? 0 : _keyframes.Values.SelectMany(v => v).DefaultIfEmpty().Max(k => k?.Time ?? 0);

    public void Play()
    {
        lock (_gate)
            _isPlaying = true;
    }

    public void Pause()
    {
        lock (_gate)
            _isPlaying = false;
    }

    public void Stop()
    {
        lock (_gate)
        {
            _isPlaying = false;
            _currentTime = 0;
        }
    }

    public void Update(double deltaSeconds)
    {
        lock (_gate)
        {
            if (!_isPlaying || _maxTime <= 0 || _keyframes.Count == 0)
                return;

            _currentTime += Math.Max(0, deltaSeconds);
            if (_currentTime > _maxTime)
                _currentTime %= _maxTime;

            ApplyCurrentTime();
        }
    }

    private static Vector3D<float> Lerp(Vector3D<float> a, Vector3D<float> b, float t)
    {
        return new Vector3D<float>(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Z + (b.Z - a.Z) * t);
    }

    private static Quaternion<float> Slerp(Quaternion<float> a, Quaternion<float> b, float t)
    {
        float dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
        if (dot < 0.0f)
        {
            b = new Quaternion<float>(-b.X, -b.Y, -b.Z, -b.W);
            dot = -dot;
        }

        if (dot > 0.9995f)
        {
            return new Quaternion<float>(
                a.X + t * (b.X - a.X),
                a.Y + t * (b.Y - a.Y),
                a.Z + t * (b.Z - a.Z),
                a.W + t * (b.W - a.W));
        }

        float theta0 = MathF.Acos(dot);
        float sinTheta0 = MathF.Sin(theta0);

        float theta = theta0 * t;
        float sinTheta = MathF.Sin(theta);

        float s0 = MathF.Cos(theta) - dot * sinTheta / sinTheta0;
        float s1 = sinTheta / sinTheta0;

        return new Quaternion<float>(
            s0 * a.X + s1 * b.X,
            s0 * a.Y + s1 * b.Y,
            s0 * a.Z + s1 * b.Z,
            s0 * a.W + s1 * b.W);
    }

    public class Keyframe
    {
        public double Time { get; internal set; }
        public Vector3D<float> Position { get; internal set; }
        public Quaternion<float> Rotation { get; internal set; }
        public Vector3D<float> Scale { get; internal set; }
        public EasingMode Easing { get; internal set; }
        public bool HasPosition { get; internal set; }
        public bool HasRotation { get; internal set; }
        public bool HasScale { get; internal set; }

        public Keyframe(double time, Vector3D<float> position, Quaternion<float> rotation, Vector3D<float> scale,
            EasingMode easing = EasingMode.Linear, bool hasPosition = true, bool hasRotation = true, bool hasScale = true)
        {
            Time = time;
            Position = position;
            Rotation = rotation;
            Scale = scale;
            Easing = easing;
            HasPosition = hasPosition;
            HasRotation = hasRotation;
            HasScale = hasScale;
        }

        public bool HasChannel(AnimationChannel channel) => channel switch
        {
            AnimationChannel.Position => HasPosition,
            AnimationChannel.Rotation => HasRotation,
            _ => HasScale
        };
    }
}
