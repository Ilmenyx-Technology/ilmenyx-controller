// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SPDX-FileCopyrightText: 2026 Flávio Henrique Meira Roque (mantido como Ilmenyx Technology)
using Ilmenyx.Core;

namespace Ilmenyx.Platform.Windows;

/// <summary>Who reported a frame, in order of preference: a DXGI or D3D9 frame also shows up in the kernel, so only one of them counts per process.</summary>
public enum FrameSource { Dxgi, D3d9, Kernel }

/// <summary>
/// Turns the presents Windows reports into the per-second rows of <see cref="MangoHudPlay"/>, for the processes of one game. Pure: times are raw
/// clock ticks and nothing here talks to Windows. Memory is one row per second and swap chain, however fast the game runs.
/// </summary>
public sealed class FrameCounter(long ticksPerSecond)
{
    private const uint PresentTest = 1; // DXGI_PRESENT_TEST: asks whether the window is visible, shows nothing
    // Occluded, no desktop access, mode change in progress (DXGI) and S_PRESENT_OCCLUDED (D3D9): accepted, but no frame reached the screen.
    private static readonly HashSet<uint> NotShown = [0x087A0001, 0x087A0005, 0x087A0008, 0x08760878];

    private readonly Lock gate = new();
    private readonly HashSet<int> pids = [];
    private readonly Dictionary<(FrameSource, int Thread), (int Pid, ulong Chain, long Time)> open = [];
    private readonly Dictionary<(int Pid, FrameSource Source, ulong Chain), Chain> chains = [];
    private long seen; // records of every program: what Windows drops is counted for all of them together

    /// <summary>Events Windows dropped while this game was measured (set when the trace ends).</summary>
    public long Lost { get; set; }
    /// <summary>More than 1 % of the records went missing: the number would come out lower than the truth.</summary>
    public bool TooManyLost { get { lock (gate) return Lost > 0 && Lost * 100 > seen + Lost; } }

    /// <summary>The game's processes right now; those seen before keep counting (a launcher hands over to the game).</summary>
    public void Track(IEnumerable<int> running) { lock (gate) pids.UnionWith(running); }

    public void Begin(FrameSource source, int pid, int thread, ulong chain, uint flags, long time)
    {
        lock (gate)
        {
            seen++;
            if (!pids.Contains(pid)) return;
            // The end of the previous one never came: Windows reports it late or lost it, and the frame itself did happen.
            if (open.Remove((source, thread), out var before)) Add(source, before.Pid, before.Chain, before.Time);
            if ((flags & PresentTest) == 0) open[(source, thread)] = (pid, chain, time);
        }
    }

    public void End(FrameSource source, int pid, int thread, uint result)
    {
        lock (gate)
        {
            seen++;
            if (!pids.Contains(pid)) return;
            if (open.Remove((source, thread), out var p) && result < 0x80000000 && !NotShown.Contains(result)) Add(source, p.Pid, p.Chain, p.Time);
        }
    }

    /// <summary>A present the kernel reports in one event, already finished.</summary>
    public void Kernel(int pid, ulong window, uint status, long time)
    {
        lock (gate) { seen++; if (pids.Contains(pid) && status < 0x80000000) Add(FrameSource.Kernel, pid, window, time); }
    }

    private void Add(FrameSource source, int pid, ulong chain, long time)
    {
        if (!chains.TryGetValue((pid, source, chain), out var c)) chains[(pid, source, chain)] = c = new(ticksPerSecond);
        c.Add(time);
    }

    /// <summary>The session of the process that showed the most frames (the launcher's window loses to the game), or null when nothing counts.</summary>
    public PlayStats? Result(string? gpu)
    {
        lock (gate)
        {
            if (TooManyLost) return null;
            foreach (var c in chains.Values) c.Finish();
            PlayStats? best = null;
            foreach (var process in chains.GroupBy(c => c.Key.Pid))
            {
                var bySource = process.GroupBy(c => c.Key.Source).OrderBy(g => g.Key).ToList();
                long most = bySource.Max(g => g.Sum(c => c.Value.Frames));
                // An OpenGL or Vulkan game may create a small DXGI window (video, overlay): a source with under a tenth of the frames is not the game's.
                var source = bySource.First(g => g.Sum(c => c.Value.Frames) * 10 >= most);
                if (MangoHudPlay.Summarize(Rows(source.Select(c => c.Value)), gpu) is { } s && (best is null || s.TypicalFps * s.ValidSeconds > best.TypicalFps * best.ValidSeconds)) best = s;
            }
            return best;
        }
    }

    /// <summary>The main swap chain, plus the ones that lived while it did not (a resolution change makes a new one). Chains side by side are not added up.</summary>
    private List<(double Fps, double Ms, double T)> Rows(IEnumerable<Chain> all)
    {
        var used = new List<Chain>();
        foreach (var c in all.Where(c => c.Frames > 0).OrderByDescending(c => c.Frames))
            if (used.All(u => c.Last <= u.First || c.First >= u.Last)) used.Add(c);
        if (used.Count == 0) return [];
        long start = used.Min(c => c.First);
        return [.. used.OrderBy(c => c.First).SelectMany(c => c.Rows).Select(r =>
        {
            double seconds = (double)r.Ticks / ticksPerSecond;
            return (r.Frames / seconds, seconds * 1000 / r.Frames, (double)(r.End - start) / ticksPerSecond);
        })];
    }

    private sealed class Chain(long second)
    {
        private readonly PriorityQueue<long, long> waiting = new();
        private long newest, segment; private int inSegment; private bool started;
        public readonly List<(long End, int Frames, long Ticks)> Rows = [];
        public long First, Last, Frames;

        /// <summary>Each processor has its own buffer, so records arrive slightly out of order: they wait two seconds and leave sorted.</summary>
        public void Add(long time)
        {
            waiting.Enqueue(time, time); newest = Math.Max(newest, time);
            while (waiting.Peek() < newest - 2 * second) Take(waiting.Dequeue());
        }

        public void Finish()
        {
            while (waiting.Count > 0) Take(waiting.Dequeue());
            Close();
        }

        private void Take(long time)
        {
            if (!started) { started = true; First = Last = segment = time; return; }
            if (time <= Last) return; // later than the two seconds allow, or the same record twice
            Frames++;
            bool stall = (time - Last) * 1000 > MangoHudPlay.StallMs * second;
            if (stall || (time - First) / second != (Last - First) / second) Close();
            inSegment++; Last = time;
            if (stall) Close(); // a row of its own, which the summary leaves out
        }

        private void Close()
        {
            if (inSegment > 0) Rows.Add((Last, inSegment, Last - segment));
            segment = Last; inSegment = 0;
        }
    }
}
