namespace StickerBench.Printer;

/// <summary>
/// Tells from the battery voltage when the charger is connected or removed, because the D11 has no known signal for it.
/// On a D11 the voltage moved about 120 mV within ten seconds either way, and otherwise stayed within about 10 mV.
/// </summary>
public sealed class PowerWatcher
{
    private const int StepMillivolts = 50;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(20), Settle = TimeSpan.FromSeconds(60);
    private readonly Queue<(DateTime Time, int Millivolts)> _recent = [];
    private DateTime _quietUntil;
    private int? _before;

    /// <summary>Null until the charger has been seen to come or go.</summary>
    public bool? PluggedIn { get; private set; }

    public void Add(DateTime time, int millivolts)
    {
        if (time < _quietUntil) return;
        if (_recent.Count > 0 && time - _recent.Last().Time > Window) Forget();
        // The charger may have been removed while nobody was looking.
        if (_before is { } b && b - millivolts >= StepMillivolts) PluggedIn = null;
        _before = null;

        while (_recent.Count > 0 && time - _recent.Peek().Time > Window) _recent.Dequeue();
        _recent.Enqueue((time, millivolts));
        if (millivolts - _recent.Min(r => r.Millivolts) >= StepMillivolts) PluggedIn = true;
        else if (_recent.Max(r => r.Millivolts) - millivolts >= StepMillivolts) PluggedIn = false;
    }

    /// <summary>Printing pulls the voltage down for a while, which says nothing about the charger.</summary>
    public void Printed(DateTime time)
    {
        Forget();
        _quietUntil = time + Settle;
    }

    private void Forget()
    {
        if (_recent.Count > 0) _before ??= _recent.Last().Millivolts;
        _recent.Clear();
    }
}
