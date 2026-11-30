using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace GoPrevis;

/// <summary>Stores changing baked channels in interleaved frame/value records. Long shots spill to disk.</summary>
internal sealed class AnimatedGltfSamples : IDisposable
{
    readonly List<Series> _series = new();
    FileStream? _scratch;
    int _residentFloats;

    internal Series New(int components, bool step = false)
    {
        var series = new Series(this, components, step);
        _series.Add(series);
        return series;
    }

    void TrackMemory(int count)
    {
        _residentFloats += count;
        if (_residentFloats < 4 * 1024 * 1024) return;
        _scratch ??= new FileStream(Path.Combine(Path.GetTempPath(), "goprevis-samples-"+Guid.NewGuid().ToString("N")),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
        _scratch.Position = _scratch.Length;
        foreach (var series in _series) series.Spill(_scratch);
        _residentFloats = 0;
    }

    public void Dispose() => _scratch?.Dispose();

    internal sealed class Series
    {
        readonly AnimatedGltfSamples _store;
        readonly List<(long Offset, int Count)> _chunks = new();
        readonly List<float> _buffer = new();
        readonly float[] _last;
        internal float[] First { get; }
        internal bool Step { get; }
        internal int Width => First.Length;
        internal int Count { get; private set; }
        internal int LastSeen { get; private set; } = -1;
        int _lastRecorded = -1;

        internal Series(AnimatedGltfSamples store, int width, bool step)
        {
            _store = store;
            First = new float[width];
            _last = new float[width];
            Step = step;
        }

        internal void Add(int frame, ReadOnlySpan<float> values, bool quaternion = false)
        {
            if (values.Length != Width || frame < 0) throw new InvalidDataException("Invalid animation sample.");
            foreach (float v in values)
                if (!float.IsFinite(v)) throw new InvalidDataException("An animation channel contains a non-finite value.");
            float sign = 1;
            if (quaternion && LastSeen >= 0)
            {
                float dot = 0;
                for (int i=0; i<4; i++) dot += _last[i]*values[i];
                if (dot < 0) sign = -1;
            }
            bool changed = false;
            for (int i=0;i<Width;i++) changed |= Math.Abs(values[i]*sign-_last[i]) > 0.0000001f;
            // Different surfaces can legitimately refer to one material. They must agree on its value.
            if (LastSeen == frame)
            {
                if (changed) throw new InvalidDataException("Two sample sources disagree about the same glTF animation target.");
                return;
            }
            if (frame != LastSeen+1) throw new InvalidDataException("A bound animation channel is missing a frame.");
            LastSeen = frame;
            if (frame == 0)
            {
                values.CopyTo(First);
                values.CopyTo(_last);
                return;
            }
            if (!changed) return;
            if (Count == 0) Record(0, First);
            // Preserve the entire plateau up to the last frame before the next linear change.
            if (!Step && _lastRecorded < frame-1) Record(frame-1, _last);
            for (int i=0;i<Width;i++) _last[i]=values[i]*sign;
            Record(frame,_last);
        }

        internal void Finish(int frameCount)
        {
            if (LastSeen != frameCount-1) throw new InvalidDataException("A bound animation channel ended before the last frame.");
            if (Count > 0) Record(frameCount,_last);
        }

        void Record(int frame, ReadOnlySpan<float> values)
        {
            // Supported shots have at most 72,000 frames, all exactly representable as float.
            _buffer.Add(frame);
            for (int i=0;i<Width;i++) _buffer.Add(values[i]);
            _lastRecorded=frame;
            Count++;
            _store.TrackMemory(Width+1);
        }

        internal void Spill(FileStream file)
        {
            if (_buffer.Count==0) return;
            _chunks.Add((file.Position,_buffer.Count));
            file.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_buffer)));
            _buffer.Clear();
            _buffer.TrimExcess();
        }

        internal delegate void Visitor(int frame, ReadOnlySpan<float> values);
        internal void Visit(Visitor visitor)
        {
            void Block(ReadOnlySpan<float> block)
            {
                for (int i=0;i<block.Length;i+=Width+1)
                    visitor((int)block[i],block.Slice(i+1,Width));
            }
            float[]? read = null;
            foreach (var (offset,count) in _chunks)
            {
                if (read==null || read.Length<count) read=new float[count];
                var scratch=_store._scratch!;
                scratch.Position=offset;
                scratch.ReadExactly(MemoryMarshal.AsBytes(read.AsSpan(0,count)));
                Block(read.AsSpan(0,count));
            }
            Block(CollectionsMarshal.AsSpan(_buffer));
        }
    }
}
