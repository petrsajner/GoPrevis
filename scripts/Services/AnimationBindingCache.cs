using System;
using System.Collections.Generic;

namespace GoPrevis;

/// <summary>
/// Structural cache for general property animation bindings so per-frame playback evaluation
/// and property-edit capture avoid repeated reflection and closure allocations.
/// </summary>
public sealed class AnimationBindingCache
{
    int _fingerprint;
    bool _valid;
    List<AnimationChannelBinding> _generalBindings = new();

    public IReadOnlyList<AnimationChannelBinding> GetOrBuild(int structuralFingerprint, Func<List<AnimationChannelBinding>> builder)
    {
        if (_valid && _fingerprint == structuralFingerprint) return _generalBindings;
        _generalBindings = builder();
        _fingerprint = structuralFingerprint;
        _valid = true;
        return _generalBindings;
    }

    public void Invalidate()
    {
        _valid = false;
        _generalBindings = new();
    }
}
