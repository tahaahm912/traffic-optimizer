using System.Text.Json.Serialization;

namespace VehicleQueue.Models;

public enum CongestionLevel { Low, Medium, High }

/// <summary>
/// Every road has two lanes that vehicles can be assigned to.
/// Main lane: the left-hand lane where ordinary vehicles queue at the stop line.
/// Emergency lane: the centre of the road, used only by emergency vehicles (the ambulance drives down the middle past the queue).
/// </summary>
public static class Lanes
{
    public const string Main = "Main";
    public const string Emergency = "Emergency";

    public static bool IsValid(string? lane) => lane == Main || lane == Emergency;
}

public class Road
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Vehicles waiting in the main-lane queue. The engine keeps this equal to the real queue, so it is never typed in by hand.</summary>
    public int VehicleCount { get; set; }
    public int Threshold { get; set; }
    /// <summary>Average waiting time (seconds) of the vehicles in the main-lane queue.</summary>
    public int WaitSeconds { get; set; }
    /// <summary>Length of the go phase in seconds. The last part of it (the signal's yellow time) is shown as yellow.</summary>
    public int CurrentGreen { get; set; }
    /// <summary>Road length in metres. Used for traffic density (vehicles per km) and to compare the queue with the road.</summary>
    public int LengthMeters { get; set; }
    /// <summary>Closed to new arrivals and route planning while true.</summary>
    public bool IsBlocked { get; set; }
    public CongestionLevel Level { get; set; }
    public DateTime LastUpdate { get; set; }

    /// <summary>Vehicle count as a whole-number percentage of the threshold.</summary>
    [JsonIgnore]
    public int LoadPercent => Threshold > 0 ? (int)((long)VehicleCount * 100 / Threshold) : 0;

    public Road Clone() => (Road)MemberwiseClone();

    public override string ToString() => $"R{Id} {Name} ({VehicleCount})";
}

/// <summary>
/// Where a vehicle is in its life.
///   Waiting : in a road's queue (main lane or emergency lane)
///   Passed  : left the front of its queue and drove through the junction
///   Removed : taken out of its queue by hand (or with its road) before it reached the junction
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VehicleStatus { Waiting, Passed, Removed }

/// <summary>One point on a vehicle's movement track: what happened, when, and on which road and lane.</summary>
public class TrackPoint
{
    public DateTime Time { get; set; }
    public int RoadId { get; set; }
    public string Lane { get; set; } = "";
    public string Action { get; set; } = "";

    public override string ToString() => $"{Time:HH:mm:ss} R{RoadId} {Lane}: {Action}";
}

public class VehicleRecord
{
    public string VehicleId { get; set; } = "";
    public string VehicleType { get; set; } = "Car";
    public int RoadId { get; set; }
    /// <summary>Lanes.Main or Lanes.Emergency. Left blank when a vehicle is created, AddVehicle picks the lane from the vehicle type.</summary>
    public string Lane { get; set; } = "";
    public DateTime ArrivalTime { get; set; }
    public int WaitSeconds { get; set; }
    public bool IsEmergency { get; set; }
    /// <summary>True when the vehicle was made by the automatic generator, false when someone added it by hand.</summary>
    public bool Generated { get; set; }
    /// <summary>Waiting, Passed or Removed. Changed only by the engine.</summary>
    public VehicleStatus Status { get; set; } = VehicleStatus.Waiting;
    /// <summary>When the vehicle left its queue (passed the junction or was removed). Null while it is waiting.</summary>
    public DateTime? DepartureTime { get; set; }
    /// <summary>Movement track, oldest first: arrival, moves to another road, type changes, departure. At most TrafficEngine.TrackLimit points.</summary>
    public TrackPoint[] Track { get; set; } = Array.Empty<TrackPoint>();

    public VehicleRecord Clone() => (VehicleRecord)MemberwiseClone();

    public override string ToString() =>
        $"{VehicleId}|{VehicleType}|R{RoadId}|{Lane}|{WaitSeconds}s{(IsEmergency ? "|EMG" : "")}";
}

public class TrafficEvent
{
    public DateTime Timestamp { get; set; }
    public int RoadId { get; set; }          // 0 means the event is not about one road
    public string Kind { get; set; } = "";
    public string Message { get; set; } = "";

    public override string ToString() =>
        $"{Timestamp:yyyy-MM-dd HH:mm:ss}  {(RoadId == 0 ? "--" : "R" + RoadId),-4} {Kind,-10} {Message}";
}

public class AppSettings
{
    public int Seed { get; set; } = 42;
    public int MaxArrivals { get; set; } = 12;
    public int MaxDepartures { get; set; } = 9;
    public int HistoryCapacity { get; set; } = 200;
    public int DefaultThreshold { get; set; } = 60;
    /// <summary>Green time given to every road (seconds). The junction animation uses it for the signal on each arm.</summary>
    public int DefaultGreen { get; set; } = 20;
    /// <summary>How many seconds of waiting every queued vehicle collects in one simulation step.</summary>
    public int StepSeconds { get; set; } = 10;
    /// <summary>The most vehicles one road's main-lane queue can hold. A vehicle arriving at a full queue is turned away.</summary>
    public int QueueCapacity { get; set; } = 100;
    /// <summary>Counter used for the IDs of generated vehicles (V-0001, V-0002, ...).</summary>
    public int NextVehicleNumber { get; set; } = 1;
    /// <summary>How many density snapshots are kept (one is taken at every simulation step).</summary>
    public int DensityHistoryCapacity { get; set; } = 30;
    /// <summary>How many vehicles that already left are remembered (for search and movement tracking). The oldest is forgotten first.</summary>
    public int DepartedCapacity { get; set; } = 300;
}

/// <summary>One traffic signal. Every road has exactly one. The green time itself is Road.CurrentGreen, so there is only one copy of it.</summary>
public class SignalRecord
{
    public int RoadId { get; set; }
    public string Location { get; set; } = "";
    public string Installed { get; set; } = "";
    public string Notes { get; set; } = "";
    /// <summary>The last seconds of the green phase that show as yellow.</summary>
    public int YellowSeconds { get; set; } = 2;
    /// <summary>Last lamp colour reported by the junction (Red, Yellow, Green, Off). Off means nobody has reported yet or the road is not on the junction.</summary>
    public string State { get; set; } = "Off";
    /// <summary>How many times this signal has turned green.</summary>
    public int SwitchCount { get; set; }
    public DateTime LastChange { get; set; }

    public SignalRecord Clone() => (SignalRecord)MemberwiseClone();
}

/// <summary>How the signals are run: Auto = fixed-time cycle. Manual = an operator holds one signal green (HoldRoadId) or all red (HoldRoadId 0).</summary>
public class SignalControl
{
    public string Mode { get; set; } = "Auto";
    public int HoldRoadId { get; set; }
    public DateTime Since { get; set; } = DateTime.Now;
}

public class SignalFile
{
    public SignalControl Control { get; set; } = new SignalControl();
    public SignalRecord[] Signals { get; set; } = Array.Empty<SignalRecord>();
}

/// <summary>One road's numbers at one moment, kept for the density charts.</summary>
public class DensitySample
{
    public int RoadId { get; set; }
    public int Vehicles { get; set; }
    public int AvgWait { get; set; }
    public int MaxWait { get; set; }
    public int QueueLengthM { get; set; }
    public double DensityPerKm { get; set; }
    public int Occupancy { get; set; }
    public CongestionLevel Level { get; set; }
}

public class DensitySnapshot
{
    public DateTime Time { get; set; }
    public int Step { get; set; }
    public DensitySample[] Roads { get; set; } = Array.Empty<DensitySample>();
}
