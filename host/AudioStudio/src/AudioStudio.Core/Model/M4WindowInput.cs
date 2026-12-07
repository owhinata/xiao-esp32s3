// SPDX-License-Identifier: MIT
using AudioStudio.Core.Audio;

namespace AudioStudio.Core.Model;

/// <summary>The spike filter's state before the source position <paramref name="Position"/>: its next input is that sample.</summary>
public sealed record SpikeCheckpoint(long Position, MainsSpike Filter);

/// <summary>
/// The samples the M4 detector ran on for windows of a file, as an
/// <see cref="M4Runner"/> read them: the source's samples, or with the spike
/// filter its output read <see cref="MainsSpike.Delay"/> samples late
/// (<see cref="SpikeFilteredInput"/>). The filter's output depends on every
/// sample before it, so the runner keeps the filter's state at the start
/// of each batch of windows (<see cref="SpikeCheckpoint"/>); a window is read
/// by running a copy of the filter from the last checkpoint at or before
/// it, which gives the very outputs the runner computed. Thread-safe: every
/// call has its own filter and buffers.
/// </summary>
public sealed class M4WindowInput
{
    private const int Chunk = 4096;
    /// <summary>Filter outputs kept while reading: more than a window.</summary>
    private const int Ring = 1 << 15;

    private readonly ISampleSource _source;
    private readonly SpikeCheckpoint[] _checkpoints;

    /// <param name="checkpoints">The filter's states in the order of their positions, the first at or before the first window; empty without the filter.</param>
    internal M4WindowInput(ISampleSource source, double? spikeFilterMainsHz, SpikeCheckpoint[] checkpoints)
    {
        if (spikeFilterMainsHz is not null && checkpoints.Length == 0)
        {
            throw new ArgumentException("The spike filter's input needs its checkpoints.", nameof(checkpoints));
        }
        _source = source;
        SpikeFilterMainsHz = spikeFilterMainsHz;
        _checkpoints = spikeFilterMainsHz is null ? [] : checkpoints;
    }

    /// <summary>The spike filter's mains frequency; null when the detector read the source's samples.</summary>
    public double? SpikeFilterMainsHz { get; }

    /// <summary>The detector's input of the window that starts at <paramref name="start"/>.</summary>
    public float[] Read(long start)
    {
        float[] result = new float[M4Model.WindowSamples];
        ReadMany([start], (_, w) => w.CopyTo(result, 0));
        return result;
    }

    /// <summary>
    /// The detector's input of the windows that start at <paramref name="starts"/>
    /// (in ascending order): <paramref name="each"/> gets the index into
    /// <paramref name="starts"/> and the window's samples, a buffer that is
    /// valid during the call. With the filter, windows close together share
    /// one run of it.
    /// </summary>
    public void ReadMany(IReadOnlyList<long> starts, Action<int, float[]> each, CancellationToken ct = default)
    {
        float[] window = new float[M4Model.WindowSamples];
        if (_checkpoints.Length == 0)
        {
            for (int i = 0; i < starts.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                _source.Read(starts[i], window);
                each(i, window);
            }
            return;
        }
        float[] ring = new float[Ring], input = new float[Chunk], output = new float[Chunk];
        MainsSpike? filter = null;
        long next = 0, previous = long.MinValue;
        for (int i = 0; i < starts.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            long start = starts[i];
            if (start < previous)
            {
                throw new ArgumentException("The window starts are not in ascending order.", nameof(starts));
            }
            previous = start;
            long from = start + MainsSpike.Delay, to = from + M4Model.WindowSamples;
            SpikeCheckpoint c = LastAtOrBefore(from);
            if (filter is null || c.Position > next)
            {
                // A copy: the checkpoint stays as it is for the next read.
                filter = c.Filter.Clone();
                next = c.Position;
            }
            while (next < to)
            {
                int n = (int)Math.Min(Chunk, to - next);
                _source.Read(next, input.AsSpan(0, n));
                filter.Process(input.AsSpan(0, n), output);
                for (int k = 0; k < n; k++)
                {
                    ring[(int)((next + k) & (Ring - 1))] = output[k];
                }
                next += n;
            }
            for (int k = 0; k < window.Length; k++)
            {
                window[k] = ring[(int)((from + k) & (Ring - 1))];
            }
            each(i, window);
        }
    }

    private SpikeCheckpoint LastAtOrBefore(long position)
    {
        int lo = 0, hi = _checkpoints.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_checkpoints[mid].Position <= position)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        if (lo == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "The window starts before the filter did.");
        }
        return _checkpoints[lo - 1];
    }
}
