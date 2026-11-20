using System;
using System.Diagnostics;

namespace NtStreamer.Client.Desktop.Playback;

/// <summary>
/// Shared media clock: video presentation starts it, audio output follows it.
/// </summary>
internal sealed class PlaybackClock
{
    private readonly object _gate = new();

    private bool _running;
    private double _startPts;
    private double _startedAt;

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    public double CurrentPts
    {
        get
        {
            lock (_gate)
            {
                return _running
                    ? _startPts + (NowSeconds() - _startedAt)
                    : 0;
            }
        }
    }

    public void Start(double pts)
    {
        lock (_gate)
        {
            _startPts = pts;
            _startedAt = NowSeconds();
            _running = true;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _running = false;
        }
    }

    private static double NowSeconds() =>
        Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}
