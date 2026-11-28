using VehicleQueue.Arrays;
using VehicleQueue.Hashing;
using VehicleQueue.LinkedLists;
using VehicleQueue.Models;

namespace VehicleQueue.Services;

/// <summary>Set while an emergency vehicle has priority. The road it is on gets the green light.</summary>
public sealed class EmergencyState
{
    public int RoadId;
    public string VehicleId = "";
    public DateTime Since;
}

/// <summary>What one simulation step did, summed over all roads.</summary>
public sealed class StepResult
{
    public int Arrived;
    public int Released;
    public int TurnedAway;
}

/// <summary>Everything known about one vehicle found by ID: the record, where it stands in its queue, and how the lookup went.</summary>
public sealed class VehicleLookup
{
    public VehicleRecord? Vehicle;
    /// <summary>1 = front of the queue. 0 when the vehicle is no longer waiting.</summary>
    public int Position;
    public int QueueLength;
    /// <summary>The hash-table lookup (bucket, probes).</summary>
    public HashLookup<VehicleRecord> Hash = new HashLookup<VehicleRecord>();
    /// <summary>How many IDs a sequential (linear) search over the same vehicles needed, for comparison.</summary>
    public int LinearComparisons;
    public int SearchedRecords;
}

/// <summary>
/// Vehicle generation and queue management.
///   Roads    : FixedArray (array of road records, active size + capacity)
///   Vehicles : DoublyLinkedList of vehicle records. Oldest vehicle at the head. The queue of a road and lane is
///              the vehicles with that road and lane, read from the head, so the vehicle nearest the head is first in line (FIFO).
///   Registry : HashTable from vehicle ID to vehicle record. Holds every waiting vehicle plus the recently departed ones,
///              so IDs stay unique and a vehicle is found by ID in O(1) on average (see TrafficEngine.Search.cs).
///   Departed : CircularDoublyLinkedList used as a ring of vehicles that already left (passed or removed), newest at the tail.
///              When it is full the oldest leaves from the head and is also forgotten by the Registry.
///   History  : CircularDoublyLinkedList used as a ring: newest event at the tail, oldest dropped from the head when full
/// </summary>
public sealed partial class TrafficEngine
{
    public AppSettings Settings = new AppSettings();
    public FixedArray<Road> Roads;
    public DoublyLinkedList<VehicleRecord> Vehicles = new DoublyLinkedList<VehicleRecord>();
    public HashTable<VehicleRecord> Registry = new HashTable<VehicleRecord>();
    public CircularDoublyLinkedList<VehicleRecord> Departed = new CircularDoublyLinkedList<VehicleRecord>();
    public CircularDoublyLinkedList<TrafficEvent> History = new CircularDoublyLinkedList<TrafficEvent>();

    public EmergencyState? Emergency;
    public bool Dirty;
    public int StepNumber;
    private Random rng;

    public const int DefaultCapacity = 10;
    /// <summary>The most movement points kept per vehicle. The oldest point is dropped first, but the arrival point is always kept.</summary>
    public const int TrackLimit = 12;

    public TrafficEngine(int capacity = DefaultCapacity)
    {
        Roads = new FixedArray<Road>(capacity);
        rng = new Random(Settings.Seed);
    }

    // ---------- setup ----------
    /// <summary>The six sample roads, each starting with the same number of waiting vehicles as the original project's sample data.</summary>
    public void LoadSampleData()
    {
        Roads = new FixedArray<Road>(DefaultCapacity);
        Vehicles.Clear();
        Registry.Clear();
        Departed.Clear();
        string[] names = { "Main Boulevard", "University Road", "Market Street", "Canal Road", "Station Road", "Industrial Road" };
        int[] lengths = SampleLengths;
        int[] counts = { 52, 38, 27, 61, 18, 9 };
        int[] waits = { 85, 60, 40, 110, 25, 12 };
        int[] limits = { 60, 60, 50, 70, 40, 40 };
        for (int i = 0; i < names.Length; i++)
        {
            Roads.Add(new Road
            {
                Id = i + 1, Name = names[i], Threshold = limits[i], CurrentGreen = Settings.DefaultGreen, LengthMeters = lengths[i], LastUpdate = DateTime.Now,
            });
        }
        for (int i = 0; i < names.Length; i++)
        {
            // the vehicle at the front of the queue has waited longest, the one at the back has just arrived
            for (int k = 0; k < counts[i]; k++)
            {
                VehicleRecord v = NewGenerated(Roads[i].Id);
                v.WaitSeconds = waits[i] * (counts[i] - k) / counts[i];
                Vehicles.InsertLast(v);
                Registry.Add(v.VehicleId, v);
            }
        }
        SyncRoads(false);
        ResetSignals();
        DensityLog.Clear();
        RecordDensity();
        Dirty = true;
    }

    public void ReseedRandom() { rng = new Random(Settings.Seed); }

    // ---------- helpers ----------
    public int FindRoadIndex(int id) => Roads.IndexOf(r => r.Id == id);

    public Road? FindRoad(int id)
    {
        int i = FindRoadIndex(id);
        return i < 0 ? null : Roads[i];
    }

    public void Log(int roadId, string kind, string message)
    {
        History.InsertLast(new TrafficEvent { Timestamp = DateTime.Now, RoadId = roadId, Kind = kind, Message = message });
        while (History.Count > Settings.HistoryCapacity) History.DeleteFirst();
        Dirty = true;
    }

    /// <summary>Recompute every congestion level. Logs a Congestion event when a road changes level.</summary>
    public void RefreshLevels(bool log = true)
    {
        for (int i = 0; i < Roads.Count; i++)
        {
            Road r = Roads[i];
            CongestionLevel now = TrafficRules.Classify(r.VehicleCount, r.Threshold);
            if (log && now != r.Level)
                Log(r.Id, "Congestion", $"{r.Name}: {TrafficRules.Label(r.Level)} -> {TrafficRules.Label(now)} ({r.VehicleCount}/{r.Threshold})");
            r.Level = now;
        }
    }

    /// <summary>
    /// Make each road's vehicle count and average wait match its real main-lane queue, then refresh the congestion levels.
    /// One pass over the list. Call after anything that adds, removes or ages vehicles.
    /// </summary>
    public void SyncRoads(bool log = true)
    {
        int n = Roads.Count;
        int[] count = new int[n];
        long[] waitSum = new long[n];
        VehicleRecord[] all = Vehicles.ToArray();
        for (int k = 0; k < all.Length; k++)
        {
            if (all[k].Lane != Lanes.Main) continue;
            int i = FindRoadIndex(all[k].RoadId);
            if (i < 0) continue;
            count[i]++;
            waitSum[i] += all[k].WaitSeconds;
        }
        for (int i = 0; i < n; i++)
        {
            Roads[i].VehicleCount = count[i];
            Roads[i].WaitSeconds = count[i] == 0 ? 0 : (int)(waitSum[i] / count[i]);
            Roads[i].LastUpdate = DateTime.Now;
        }
        RefreshLevels(log);
        Dirty = true;
    }

    // ---------- queues ----------
    /// <summary>The vehicles in one road's lane, front of the queue first.</summary>
    public VehicleRecord[] QueueOf(int roadId, string lane)
    {
        VehicleRecord[] all = Vehicles.ToArray();
        int n = 0;
        for (int i = 0; i < all.Length; i++) if (all[i].RoadId == roadId && all[i].Lane == lane) n++;
        VehicleRecord[] queue = new VehicleRecord[n];
        int at = 0;
        for (int i = 0; i < all.Length; i++) if (all[i].RoadId == roadId && all[i].Lane == lane) queue[at++] = all[i];
        return queue;
    }

    public int QueueLength(int roadId, string lane)
    {
        VehicleRecord[] all = Vehicles.ToArray();
        int n = 0;
        for (int i = 0; i < all.Length; i++) if (all[i].RoadId == roadId && all[i].Lane == lane) n++;
        return n;
    }

    public int TotalQueued() => Vehicles.Count;

    public int CountLevel(CongestionLevel level)
    {
        int c = 0;
        for (int i = 0; i < Roads.Count; i++) if (Roads[i].Level == level) c++;
        return c;
    }

    // ---------- vehicle generation ----------
    private string NextId()
    {
        while (true)
        {
            string id = "V-" + Settings.NextVehicleNumber.ToString("D4");
            Settings.NextVehicleNumber++;
            if (!Registry.ContainsKey(id)) return id;
        }
    }

    /// <summary>Weighted random type: mostly cars, some bikes, a few buses and trucks. The generator never makes emergency vehicles.</summary>
    private string RandomType()
    {
        int roll = rng.Next(100);
        if (roll < 60) return "Car";
        if (roll < 82) return "Bike";
        if (roll < 91) return "Truck";
        return "Bus";
    }

    private VehicleRecord NewGenerated(int roadId)
    {
        VehicleRecord v = new VehicleRecord
        {
            VehicleId = NextId(), VehicleType = RandomType(), RoadId = roadId, Lane = Lanes.Main,
            ArrivalTime = DateTime.Now, WaitSeconds = 0, IsEmergency = false, Generated = true, Status = VehicleStatus.Waiting,
        };
        AddTrack(v, "Generated, joined the back of the queue");
        return v;
    }

    /// <summary>Make up to 'count' vehicles and put them at the back of a road's main-lane queue. Returns how many fitted.</summary>
    public int Generate(int roadId, int count)
    {
        Road road = FindRoad(roadId) ?? throw new KeyNotFoundException($"No road with ID {roadId}.");
        if (road.IsBlocked) throw new InvalidOperationException($"Road '{road.Name}' is blocked and cannot accept generated vehicles.");
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), "Count cannot be negative.");
        int room = Settings.QueueCapacity - QueueLength(roadId, Lanes.Main);
        int added = 0;
        while (added < count && added < room)
        {
            VehicleRecord v = NewGenerated(roadId);
            Vehicles.InsertLast(v);
            Registry.Add(v.VehicleId, v);
            added++;
        }
        return added;
    }

    // ---------- adding and removing vehicles ----------
    /// <summary>
    /// Add a vehicle by hand. A blank ID gets the next generated ID. The lane is checked: only emergency vehicles use the
    /// emergency lane, and they must use it. 'toFront' puts an ordinary vehicle at the front of its queue instead of the back.
    /// </summary>
    public VehicleRecord AddVehicle(VehicleRecord v, bool toFront = false)
    {
        Road road = FindRoad(v.RoadId) ?? throw new KeyNotFoundException($"No road with ID {v.RoadId}.");
        if (road.IsBlocked) throw new InvalidOperationException($"Road '{road.Name}' is blocked and cannot accept new vehicles.");
        if (v.WaitSeconds < 0) throw new ArgumentOutOfRangeException(nameof(v), "Waiting time cannot be negative.");
        string type = string.IsNullOrWhiteSpace(v.VehicleType) ? "Car" : v.VehicleType;
        v.VehicleType = TrafficRules.NormalizeType(type)
            ?? throw new ArgumentException($"Unknown vehicle type '{type.Trim()}'. Use one of: {string.Join(", ", TrafficRules.VehicleTypes)}.");
        if (TrafficRules.IsEmergencyType(v.VehicleType)) v.IsEmergency = true;
        else if (v.IsEmergency) throw new InvalidOperationException($"A {v.VehicleType} is not an emergency vehicle. Choose the type Ambulance for an emergency vehicle.");
        if (string.IsNullOrWhiteSpace(v.Lane)) v.Lane = v.IsEmergency ? Lanes.Emergency : Lanes.Main;
        if (!Lanes.IsValid(v.Lane)) throw new ArgumentException($"Lane must be '{Lanes.Main}' or '{Lanes.Emergency}'.");
        if (v.IsEmergency && v.Lane != Lanes.Emergency) throw new InvalidOperationException("Emergency vehicles must use the emergency lane (the centre of the road).");
        if (!v.IsEmergency && v.Lane == Lanes.Emergency) throw new InvalidOperationException("Only emergency vehicles can use the emergency lane. Choose the main lane for this vehicle.");

        v.VehicleId = string.IsNullOrWhiteSpace(v.VehicleId) ? NextId() : v.VehicleId.Trim();
        string? idProblem = TrafficRules.ValidateId(v.VehicleId);
        if (idProblem != null) throw new ArgumentException(idProblem);
        VehicleRecord? same = Registry.Get(v.VehicleId);
        if (same != null)
            throw new InvalidOperationException(same.Status == VehicleStatus.Waiting
                ? $"Vehicle ID '{v.VehicleId}' already exists (duplicate IDs are rejected)."
                : $"Vehicle ID '{v.VehicleId}' was already used by a vehicle that {(same.Status == VehicleStatus.Passed ? "passed the junction" : "was removed")} recently. Choose another ID.");
        if (v.Lane == Lanes.Main && QueueLength(v.RoadId, Lanes.Main) >= Settings.QueueCapacity)
            throw new InvalidOperationException($"The queue on {road.Name} is full ({Settings.QueueCapacity} vehicles). Release some vehicles first.");
        v.ArrivalTime = DateTime.Now;
        v.Generated = false;
        v.Status = VehicleStatus.Waiting;
        v.DepartureTime = null;
        v.Track = Array.Empty<TrackPoint>();

        string where;
        if (v.IsEmergency) { Vehicles.InsertFirst(v); where = "front of the emergency lane"; }
        else if (toFront)
        {
            int first = Vehicles.FindIndex(x => x.RoadId == v.RoadId && x.Lane == Lanes.Main);
            if (first < 0) Vehicles.InsertLast(v); else Vehicles.InsertAt(first, v);
            where = "front of the queue";
        }
        else { Vehicles.InsertLast(v); where = "back of the queue"; }
        Registry.Add(v.VehicleId, v);
        AddTrack(v, $"Added by hand, joined the {where}");

        Log(v.RoadId, "Vehicle", $"Vehicle {v.VehicleId} ({v.VehicleType}) added to the {where} on {road.Name}{(v.IsEmergency ? " [EMERGENCY]" : "")}");
        if (v.IsEmergency) TriggerEmergency(v.RoadId, v.VehicleId);
        SyncRoads();
        return v;
    }

    public VehicleRecord RemoveVehicle(string id)
    {
        int i = Vehicles.FindIndex(x => string.Equals(x.VehicleId, id, StringComparison.OrdinalIgnoreCase));
        if (i < 0) throw new KeyNotFoundException($"No vehicle '{id}'.");
        VehicleRecord v = Vehicles.DeleteAt(i);
        Log(v.RoadId, "Vehicle", $"Vehicle {v.VehicleId} removed from the {(v.Lane == Lanes.Main ? "queue" : "emergency lane")}");
        Depart(v, VehicleStatus.Removed, "Removed by hand");
        SyncRoads();
        return v;
    }

    /// <summary>
    /// Let vehicles leave the front of a queue (they drive through the junction). First in, first out.
    /// Returns the vehicles that left, front first. Fewer than 'count' leave if the queue is shorter.
    /// </summary>
    public VehicleRecord[] Release(int roadId, string lane, int count)
    {
        Road road = FindRoad(roadId) ?? throw new KeyNotFoundException($"No road with ID {roadId}.");
        if (!Lanes.IsValid(lane)) throw new ArgumentException($"Lane must be '{Lanes.Main}' or '{Lanes.Emergency}'.");
        if (count < 1) throw new ArgumentOutOfRangeException(nameof(count), "Release at least one vehicle.");
        VehicleRecord[] leaving = new VehicleRecord[count];
        int done = 0;
        while (done < count)
        {
            int i = Vehicles.FindIndex(x => x.RoadId == roadId && x.Lane == lane);
            if (i < 0) break;
            leaving[done++] = Vehicles.DeleteAt(i);
        }
        if (done == 0) throw new InvalidOperationException($"The {(lane == Lanes.Main ? "main" : "emergency")} lane on {road.Name} has no vehicles waiting.");
        VehicleRecord[] gone = new VehicleRecord[done];
        for (int i = 0; i < done; i++) gone[i] = leaving[i];
        long waited = 0;
        for (int i = 0; i < done; i++)
        {
            waited += gone[i].WaitSeconds;
            Depart(gone[i], VehicleStatus.Passed, $"Released from the front, passed the junction after waiting {gone[i].WaitSeconds}s");
        }
        Log(roadId, "Release", $"{road.Name}: {done} vehicle(s) released from the front of the {(lane == Lanes.Main ? "main" : "emergency")} lane, average wait {waited / done}s");
        SyncRoads();
        return gone;
    }

    // ---------- emergency vehicles ----------
    /// <summary>The road with an emergency vehicle gets the green light. A newer emergency on another road takes over.</summary>
    public void TriggerEmergency(int roadId, string vehicleId)
    {
        Road road = FindRoad(roadId) ?? throw new KeyNotFoundException($"No road with ID {roadId}.");
        Emergency = new EmergencyState { RoadId = roadId, VehicleId = vehicleId, Since = DateTime.Now };
        Log(roadId, "Emergency", $"Emergency vehicle {vehicleId} on {road.Name}: its signal goes green, the others wait");
    }

    /// <summary>
    /// The emergency vehicles have passed. They leave the emergency lane and the normal signal cycle resumes.
    /// Returns false if no emergency was active.
    /// </summary>
    public bool ClearEmergency()
    {
        if (Emergency == null) return false;
        EmergencyState done = Emergency;
        Emergency = null;
        int removed = 0;
        while (true)
        {
            int i = Vehicles.FindIndex(x => x.Lane == Lanes.Emergency);
            if (i < 0) break;
            Depart(Vehicles.DeleteAt(i), VehicleStatus.Passed, "Passed the junction on the emergency green");
            removed++;
        }
        Road? road = FindRoad(done.RoadId);
        Log(done.RoadId, "Emergency", $"Emergency vehicle {done.VehicleId} has passed ({removed} left the emergency lane): normal cycle resumes after {(road == null ? "that road" : road.Name)}");
        SyncRoads();
        return true;
    }

    /// <summary>Call when a vehicle leaves the lists. If it was the emergency vehicle, the priority ends.</summary>
    public void VehicleRemoved(VehicleRecord v)
    {
        if (Emergency != null && string.Equals(Emergency.VehicleId, v.VehicleId, StringComparison.OrdinalIgnoreCase)) { Emergency = null; Log(v.RoadId, "Emergency", $"Emergency vehicle {v.VehicleId} left: priority ends"); }
    }

    // ---------- simulation ----------
    /// <summary>
    /// One step of automatic generation and movement, for every road:
    ///   1. vehicles at the front of the main-lane queue leave (random 0..MaxDepartures, plus 1 extra per 20 s of green),
    ///   2. everyone still waiting collects StepSeconds of waiting time,
    ///   3. new vehicles arrive at the back (random 0..MaxArrivals). A full queue turns arrivals away.
    /// </summary>
    public StepResult Step()
    {
        if (Roads.Count == 0) throw new InvalidOperationException("There are no roads to simulate.");
        StepNumber++;
        StepResult total = new StepResult();
        for (int i = 0; i < Roads.Count; i++)
        {
            Road r = Roads[i];
            int arrivals = r.IsBlocked ? 0 : rng.Next(0, Settings.MaxArrivals + 1);
            int departures = rng.Next(0, Settings.MaxDepartures + 1);
            departures += r.CurrentGreen / 20;

            // 1. departures: first in, first out
            int left = 0;
            while (left < departures)
            {
                int at = Vehicles.FindIndex(x => x.RoadId == r.Id && x.Lane == Lanes.Main);
                if (at < 0) break;
                VehicleRecord gone = Vehicles.DeleteAt(at);
                Depart(gone, VehicleStatus.Passed, $"Passed the junction in step {StepNumber} after waiting {gone.WaitSeconds}s");
                left++;
            }
            // 2. waiting time grows for everyone still in a main-lane queue on this road
            VehicleRecord[] queue = QueueOf(r.Id, Lanes.Main);
            for (int k = 0; k < queue.Length; k++) queue[k].WaitSeconds += Settings.StepSeconds;
            // 3. arrivals
            int fitted = r.IsBlocked ? 0 : Generate(r.Id, arrivals);
            total.Arrived += fitted;
            total.TurnedAway += arrivals - fitted;
            total.Released += left;
        }
        Log(0, "Simulation", $"Step {StepNumber} (seed {Settings.Seed}): {total.Arrived} arrived, {total.Released} left, {total.TurnedAway} turned away, {TotalQueued()} waiting");
        SyncRoads();
        RecordDensity();
        return total;
    }

    public void ResetSimulation()
    {
        Settings.NextVehicleNumber = 1;
        Emergency = null;
        History.Clear();
        StepNumber = 0;
        ReseedRandom();
        LoadSampleData();
        Log(0, "Simulation", "Reset to the sample data");
    }
}
