using System;
using System.Collections.Generic;
using Silk.NET.Maths;

namespace VirtualPathCore.Services;

/// <summary>A measured segment between two world-space points (metres).</summary>
public readonly record struct MeasurementData(Vector3D<float> A, Vector3D<float> B)
{
    public Vector3D<float> Delta => B - A;
    public float Distance => Vector3D.Distance(A, B);
    public Vector3D<float> Midpoint => (A + B) * 0.5f;
}

/// <summary>
/// World-space measurement segments plus the in-progress pick preview. Owned by
/// <see cref="SceneService"/> so the renderer can draw lines/markers without knowing
/// about the UI view model.
/// </summary>
public sealed class MeasurementOverlay
{
    private readonly List<MeasurementData> _segments = new();
    private Vector3D<float>? _pendingA;
    private Vector3D<float>? _previewB;

    public IReadOnlyList<MeasurementData> Segments => _segments;
    public Vector3D<float>? PendingA => _pendingA;
    public Vector3D<float>? PreviewB => _previewB;
    public bool HasPending => _pendingA.HasValue;

    /// <summary>Raised whenever segments or the pending preview changed.</summary>
    public event Action? Changed;

    public void SetAll(IEnumerable<MeasurementData> segments)
    {
        _segments.Clear();
        if (segments != null)
            _segments.AddRange(segments);
        _pendingA = null;
        _previewB = null;
        Notify();
    }

    public void Add(MeasurementData segment)
    {
        _segments.Add(segment);
        _pendingA = null;
        _previewB = null;
        Notify();
    }

    public bool RemoveAt(int index)
    {
        if (index < 0 || index >= _segments.Count)
            return false;
        _segments.RemoveAt(index);
        Notify();
        return true;
    }

    public void Clear()
    {
        _segments.Clear();
        _pendingA = null;
        _previewB = null;
        Notify();
    }

    public void SetPending(Vector3D<float>? a, Vector3D<float>? previewB)
    {
        _pendingA = a;
        _previewB = previewB;
        Notify();
    }

    public void SetPreview(Vector3D<float>? previewB)
    {
        if (_previewB == previewB)
            return;
        _previewB = previewB;
        Notify();
    }

    private void Notify() => Changed?.Invoke();
}
