using VehicleQueue.Arrays;
using VehicleQueue.Models;

namespace VehicleQueue.Services;

/// <summary>
/// Module: Traffic Signal Management.
///   Signals : FixedArray of signal records, one per road (same order as Roads).
///   Control : how the signals are run. Auto = fixed-time cycle, Manual = an operator holds one signal green or all signals red.
///
/// The lamps themselves change on the junction clock (junction-sim.js in the browser, which also waits for the crossing to be empty).
/// This class holds everything that must be kept and checked: timings, signal information, the control mode, and the switch counts
/// that the junction reports back. The green time of a signal is Road.CurrentGreen, so the junction, the vehicle generator and this
/// module all read the same number.
/// </summary>
public sealed partial class TrafficEngine
{
    public FixedArray<SignalRecord> Signals = new FixedArray<SignalRecord>(DefaultCapacity);
    public SignalControl Control = new SignalControl();

    public const int DefaultYellow = 2;

    // ---------- lookup ----------
    public SignalRecord? FindSignal(int roadId)
    {
        int i = Signals.IndexOf(s => s.RoadId == roadId);
        return i < 0 ? null : Signals[i];
    }

    private SignalRecord SignalOf(int roadId) =>
        FindSignal(roadId) ?? throw new KeyNotFoundException($"No signal for road {roadId}.");

    private Road RoadOf(int roadId) =>
        FindRoad(roadId) ?? throw new KeyNotFoundException($"No road with ID {roadId}.");

    /// <summary>Total length of one full round of green phases for the given roads, with the shortest all-red gap after each.</summary>
    public int CycleSeconds(int[] roadIds)
    {
        int total = 0;
        for (int i = 0; i < roadIds.Length; i++)
        {
            Road? r = FindRoad(roadIds[i]);
            if (r != null) total += r.CurrentGreen + TrafficRules.AllRedSeconds;
        }
        return total;
    }

    // ---------- setup ----------
    /// <summary>Make sure every road has a signal and no signal points at a missing road. Keeps the signals in road order.</summary>
    public void EnsureSignals()
    {
        FixedArray<SignalRecord> fresh = new FixedArray<SignalRecord>(Math.Max(DefaultCapacity, Roads.Count));
        for (int i = 0; i < Roads.Count; i++)
        {
            Road r = Roads[i];
            SignalRecord? existing = FindSignal(r.Id);
            if (existing == null)
            {
                existing = new SignalRecord
                {
                    RoadId = r.Id, Location = r.Name + ", stop line", Installed = DateTime.Now.ToString("yyyy-MM-dd"),
                    YellowSeconds = DefaultYellow, LastChange = DateTime.Now,
                };
            }
            if (TrafficRules.ValidateTiming(Math.Max(r.CurrentGreen, TrafficRules.MinGreen), existing.YellowSeconds) != null) existing.YellowSeconds = DefaultYellow;
            fresh.Add(existing);
        }
        Signals = fresh;
        if (Control.Mode != "Manual" && Control.Mode != "Auto") Control.Mode = "Auto";
        if (Control.Mode == "Manual" && Control.HoldRoadId != 0 && FindRoad(Control.HoldRoadId) == null) { Control.Mode = "Auto"; Control.HoldRoadId = 0; }
        if (Control.Mode == "Auto") Control.HoldRoadId = 0;
    }

    /// <summary>Back to the sample signals: default timings, automatic mode, no stored lamp colours.</summary>
    public void ResetSignals()
    {
        Signals = new FixedArray<SignalRecord>(Math.Max(DefaultCapacity, Roads.Count));
        Control = new SignalControl { Mode = "Auto", HoldRoadId = 0, Since = DateTime.Now };
        for (int i = 0; i < Roads.Count; i++) Roads[i].CurrentGreen = Settings.DefaultGreen;
        EnsureSignals();
    }

    // ---------- timings ----------
    /// <summary>Set the fixed timing of one signal. Green is the whole go phase, yellow is its last part.</summary>
    public void SetTiming(int roadId, int green, int yellow)
    {
        Road road = RoadOf(roadId);
        SignalRecord sig = SignalOf(roadId);
        string? problem = TrafficRules.ValidateTiming(green, yellow);
        if (problem != null) throw new ArgumentException(problem);
        road.CurrentGreen = green;
        sig.YellowSeconds = yellow;
        Log(roadId, "Signal", $"{road.Name}: timing set to green {green}s (last {yellow}s yellow)");
        Dirty = true;
    }

    /// <summary>Give every signal the same fixed timing.</summary>
    public void SetTimingAll(int green, int yellow)
    {
        string? problem = TrafficRules.ValidateTiming(green, yellow);
        if (problem != null) throw new ArgumentException(problem);
        for (int i = 0; i < Roads.Count; i++)
        {
            Roads[i].CurrentGreen = green;
            SignalOf(Roads[i].Id).YellowSeconds = yellow;
        }
        Log(0, "Signal", $"All signals set to green {green}s (last {yellow}s yellow)");
        Dirty = true;
    }

    // ---------- signal information ----------
    public void SetSignalInfo(int roadId, string? location, string? installed, string? notes)
    {
        Road road = RoadOf(roadId);
        SignalRecord sig = SignalOf(roadId);
        string loc = (location ?? "").Trim();
        string note = (notes ?? "").Trim();
        string inst = (installed ?? "").Trim();
        if (loc.Length == 0) throw new ArgumentException("Location cannot be empty.");
        if (loc.Length > 80) throw new ArgumentException("Location can be at most 80 characters.");
        if (note.Length > 200) throw new ArgumentException("Notes can be at most 200 characters.");
        if (inst.Length > 0)
        {
            if (!DateTime.TryParseExact(inst, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out DateTime when))
                throw new ArgumentException("Installed date must look like 2025-03-14.");
            if (when.Date > DateTime.Now.Date) throw new ArgumentException("Installed date cannot be in the future.");
        }
        sig.Location = loc; sig.Notes = note; sig.Installed = inst;
        Log(roadId, "Signal", $"{road.Name}: signal information updated");
        Dirty = true;
    }

    // ---------- control and switching ----------
    /// <summary>Hold one signal green. The junction first takes the current green through yellow and all-red, then holds this one.</summary>
    public void HoldGreen(int roadId)
    {
        Road road = RoadOf(roadId);
        Control = new SignalControl { Mode = "Manual", HoldRoadId = roadId, Since = DateTime.Now };
        Log(roadId, "Signal", $"Manual control: {road.Name} held green");
        Dirty = true;
    }

    /// <summary>Stop everything: the green signal goes through yellow to red and all signals are held red.</summary>
    public void HoldAllRed()
    {
        Control = new SignalControl { Mode = "Manual", HoldRoadId = 0, Since = DateTime.Now };
        Log(0, "Signal", "Manual control: all signals held red");
        Dirty = true;
    }

    /// <summary>Back to the fixed-time cycle. Returns false if it was already automatic.</summary>
    public bool ReleaseToAuto()
    {
        if (Control.Mode == "Auto") return false;
        Control = new SignalControl { Mode = "Auto", HoldRoadId = 0, Since = DateTime.Now };
        Log(0, "Signal", "Automatic control: fixed-time cycle resumes");
        Dirty = true;
        return true;
    }

    /// <summary>Write a switch command into the history (the junction clock carries it out).</summary>
    public void LogSwitch(int roadId, string text)
    {
        Log(roadId, "Signal", text);
    }

    // ---------- what the junction reports ----------
    /// <summary>
    /// The junction reports the lamp colour of a signal. A change is remembered; a change to Green counts as one switch.
    /// Returns true if the colour was different from the last report.
    /// </summary>
    public bool ReportState(int roadId, string state)
    {
        SignalRecord? sig = FindSignal(roadId);
        if (sig == null) return false;
        string clean = Array.Find(TrafficRules.LightStates, x => string.Equals(x, state, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"Unknown light colour '{state}'.");
        if (sig.State == clean) return false;
        sig.State = clean;
        sig.LastChange = DateTime.Now;
        if (clean == "Green") { sig.SwitchCount++; Dirty = true; }
        return true;
    }

    public int CountState(string state)
    {
        int n = 0;
        for (int i = 0; i < Signals.Count; i++) if (Signals[i].State == state) n++;
        return n;
    }
}
