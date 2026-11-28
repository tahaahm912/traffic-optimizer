using VehicleQueue.Models;
using VehicleQueue.Searching;

namespace VehicleQueue.Services;

/// <summary>
/// Vehicle management: movement tracking, departed vehicles, finding a vehicle by ID (hash table) and by filter (linear search),
/// counting types and changing a waiting vehicle. The vehicles themselves stay in the one doubly linked list in TrafficEngine.cs.
/// </summary>
public sealed partial class TrafficEngine
{
    // ---------- movement tracking ----------
    /// <summary>Add one point to a vehicle's movement track. Keeps the arrival point and the newest ones when the track is full.</summary>
    public static void AddTrack(VehicleRecord v, string action)
    {
        TrackPoint p = new TrackPoint { Time = DateTime.Now, RoadId = v.RoadId, Lane = v.Lane, Action = action };
        TrackPoint[] old = v.Track ?? Array.Empty<TrackPoint>();
        TrackPoint[] track;
        if (old.Length < TrackLimit)
        {
            track = new TrackPoint[old.Length + 1];
            for (int i = 0; i < old.Length; i++) track[i] = old[i];
        }
        else
        {
            track = new TrackPoint[TrackLimit];
            track[0] = old[0];                                            // the arrival point stays
            for (int i = 2; i < old.Length; i++) track[i - 1] = old[i];   // drop the oldest point after it
        }
        track[track.Length - 1] = p;
        v.Track = track;
    }

    /// <summary>A vehicle has already been taken out of the list: mark it Passed or Removed, remember it in the Departed ring, forget the oldest if full.</summary>
    private void Depart(VehicleRecord v, VehicleStatus how, string action)
    {
        v.Status = how;
        v.DepartureTime = DateTime.Now;
        AddTrack(v, action);
        Departed.InsertLast(v);
        while (Departed.Count > Settings.DepartedCapacity)
        {
            VehicleRecord oldest = Departed.DeleteFirst();
            Registry.Remove(oldest.VehicleId);
        }
        VehicleRemoved(v);
        Dirty = true;
    }

    // ---------- lists of vehicles ----------
    /// <summary>Every waiting vehicle, in the order of the vehicle list (oldest first).</summary>
    public VehicleRecord[] AllWaiting() => Vehicles.ToArray();

    /// <summary>Waiting vehicles followed by the remembered departed vehicles (newest departure first).</summary>
    public VehicleRecord[] AllKnown()
    {
        VehicleRecord[] waiting = AllWaiting();
        VehicleRecord[] gone = Departed.ToArray();
        VehicleRecord[] all = new VehicleRecord[waiting.Length + gone.Length];
        for (int i = 0; i < waiting.Length; i++) all[i] = waiting[i];
        for (int i = 0; i < gone.Length; i++) all[waiting.Length + i] = gone[gone.Length - 1 - i];
        return all;
    }

    /// <summary>True when the links of the vehicle list and the departed ring are correct and the hash table holds exactly the waiting plus departed vehicles.</summary>
    public bool CheckQueues()
    {
        if (!Vehicles.CheckLinks() || !Departed.CheckLinks()) return false;
        if (Registry.Count != Vehicles.Count + Departed.Count) return false;
        VehicleRecord[] all = AllKnown();
        for (int i = 0; i < all.Length; i++) if (!ReferenceEquals(Registry.Get(all[i].VehicleId), all[i])) return false;
        return true;
    }

    /// <summary>How many waiting vehicles there are of each type, in the order of TrafficRules.VehicleTypes.</summary>
    public int[] CountByType()
    {
        int[] counts = new int[TrafficRules.VehicleTypes.Length];
        VehicleRecord[] all = AllWaiting();
        for (int i = 0; i < all.Length; i++)
            for (int t = 0; t < counts.Length; t++)
                if (all[i].VehicleType == TrafficRules.VehicleTypes[t]) { counts[t]++; break; }
        return counts;
    }

    // ---------- searching ----------
    /// <summary>Find a vehicle by ID through the hash table. O(1) on average. Null when no vehicle with that ID is known.</summary>
    public VehicleRecord? FindVehicle(string id) => Registry.Get(id);

    /// <summary>1-based place of a waiting vehicle in its road and lane queue (1 = front), or 0 if it is not waiting.</summary>
    public int QueuePosition(VehicleRecord v)
    {
        if (v.Status != VehicleStatus.Waiting) return 0;
        VehicleRecord[] all = Vehicles.ToArray();
        int pos = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].RoadId == v.RoadId && all[i].Lane == v.Lane) pos++;
            if (ReferenceEquals(all[i], v)) return pos;
        }
        return 0;
    }

    /// <summary>
    /// Look a vehicle up by ID with the hash table, and also count what a linear search over the same vehicles would cost,
    /// so the two can be compared on the page.
    /// </summary>
    public VehicleLookup LookupVehicle(string id)
    {
        VehicleLookup r = new VehicleLookup { Hash = Registry.Find(id) };
        r.Vehicle = r.Hash.Value;
        VehicleRecord[] all = AllKnown();
        r.SearchedRecords = all.Length;
        VehicleSearch.LinearById(all, id, out r.LinearComparisons);
        if (r.Vehicle != null && r.Vehicle.Status == VehicleStatus.Waiting)
        {
            r.Position = QueuePosition(r.Vehicle);
            r.QueueLength = QueueLength(r.Vehicle.RoadId, r.Vehicle.Lane);
        }
        return r;
    }

    /// <summary>Linear search over waiting vehicles (and departed ones too when the query asks for Passed or Removed).</summary>
    public SearchResult Search(VehicleQuery q, bool includeDeparted)
    {
        return VehicleSearch.Filter(includeDeparted ? AllKnown() : AllWaiting(), q);
    }

    // ---------- changing a waiting vehicle ----------
    /// <summary>
    /// Change a waiting vehicle's information: its type and/or its road. Moving to another road puts an ordinary vehicle at the
    /// back of that road's queue (an ambulance goes to the front of the emergency lane, as when it is added). It keeps its waiting
    /// time. An ordinary vehicle cannot become an emergency vehicle, or the other way round, because that would change its lane:
    /// remove it and add it again instead. A blocked road does not accept vehicles.
    /// </summary>
    public VehicleRecord UpdateVehicle(string id, string? newType, int? newRoadId)
    {
        VehicleRecord v = Registry.Get(id) ?? throw new KeyNotFoundException($"No vehicle '{id}'.");
        if (v.Status != VehicleStatus.Waiting) throw new InvalidOperationException($"Vehicle {v.VehicleId} is no longer waiting ({v.Status}). Only waiting vehicles can be changed.");
        bool changed = false;

        if (!string.IsNullOrWhiteSpace(newType))
        {
            string type = TrafficRules.NormalizeType(newType)
                ?? throw new ArgumentException($"Unknown vehicle type '{newType.Trim()}'. Use one of: {string.Join(", ", TrafficRules.VehicleTypes)}.");
            if (TrafficRules.IsEmergencyType(type) != v.IsEmergency)
                throw new InvalidOperationException(v.IsEmergency
                    ? "An emergency vehicle cannot become an ordinary vehicle: it would have to leave the emergency lane. Remove it and add it again."
                    : "An ordinary vehicle cannot become an emergency vehicle: it would have to move to the emergency lane. Remove it and add it again.");
            if (type != v.VehicleType)
            {
                string old = v.VehicleType;
                v.VehicleType = type;
                AddTrack(v, $"Type changed from {old} to {type}");
                Log(v.RoadId, "Vehicle", $"Vehicle {v.VehicleId}: type changed from {old} to {type}");
                changed = true;
            }
        }

        if (newRoadId != null && newRoadId.Value != v.RoadId)
        {
            Road from = FindRoad(v.RoadId) ?? throw new KeyNotFoundException($"No road with ID {v.RoadId}.");
            Road to = FindRoad(newRoadId.Value) ?? throw new KeyNotFoundException($"No road with ID {newRoadId.Value}.");
            if (to.IsBlocked) throw new InvalidOperationException($"Road '{to.Name}' is blocked and cannot accept vehicles.");
            if (v.Lane == Lanes.Main && QueueLength(to.Id, Lanes.Main) >= Settings.QueueCapacity)
                throw new InvalidOperationException($"The queue on {to.Name} is full ({Settings.QueueCapacity} vehicles).");
            int at = Vehicles.FindIndex(x => ReferenceEquals(x, v));
            if (at < 0) throw new InvalidOperationException($"Vehicle {v.VehicleId} was not found in its queue.");
            Vehicles.DeleteAt(at);
            v.RoadId = to.Id;
            string where;
            if (v.IsEmergency) { Vehicles.InsertFirst(v); where = "the front of the emergency lane"; }
            else { Vehicles.InsertLast(v); where = "the back of the queue"; }
            AddTrack(v, $"Moved from R{from.Id} {from.Name} to {where} on R{to.Id} {to.Name}");
            Log(to.Id, "Vehicle", $"Vehicle {v.VehicleId} moved from {from.Name} to {where} on {to.Name}");
            if (Emergency != null && string.Equals(Emergency.VehicleId, v.VehicleId, StringComparison.OrdinalIgnoreCase))
            {
                Emergency.RoadId = to.Id;
                Log(to.Id, "Emergency", $"Emergency vehicle {v.VehicleId} is now on {to.Name}: its signal goes green");
            }
            changed = true;
        }

        if (!changed) throw new InvalidOperationException("Nothing to change: choose a different type or road.");
        SyncRoads();
        return v;
    }

    // ---------- loading saved vehicles ----------
    /// <summary>Put a saved waiting vehicle back at the back of the vehicle list. Returns an error text, or null when it was accepted.</summary>
    public string? RestoreWaiting(VehicleRecord v)
    {
        if (v == null) return "empty record";
        string? idProblem = TrafficRules.ValidateId((v.VehicleId ?? "").Trim());
        if (idProblem != null) return idProblem;
        string? type = TrafficRules.NormalizeType(v.VehicleType);
        if (type == null) return $"unknown type '{v.VehicleType}'";
        v.VehicleType = type;
        if (v.WaitSeconds < 0) return "negative wait";
        if (!Lanes.IsValid(v.Lane)) return "invalid lane";
        if ((v.Lane == Lanes.Emergency) != v.IsEmergency || v.IsEmergency != TrafficRules.IsEmergencyType(type)) return "lane does not match the vehicle type";
        if (v.Status != VehicleStatus.Waiting) return "not waiting";
        if (FindRoad(v.RoadId) == null) return $"no road {v.RoadId}";
        if (Registry.ContainsKey(v.VehicleId)) return $"duplicate ID {v.VehicleId}";
        v.Track ??= Array.Empty<TrackPoint>();
        v.DepartureTime = null;
        Vehicles.InsertLast(v);
        Registry.Add(v.VehicleId, v);
        return null;
    }

    /// <summary>Put a saved departed vehicle back into the Departed ring. Returns an error text, or null when it was accepted.</summary>
    public string? RestoreDeparted(VehicleRecord v)
    {
        if (v == null) return "empty record";
        if (TrafficRules.ValidateId((v.VehicleId ?? "").Trim()) != null) return "invalid ID";
        if (v.Status == VehicleStatus.Waiting) return "still marked as waiting";
        if (Registry.ContainsKey(v.VehicleId)) return $"duplicate ID {v.VehicleId}";
        v.Track ??= Array.Empty<TrackPoint>();
        Departed.InsertLast(v);
        Registry.Add(v.VehicleId, v);
        while (Departed.Count > Settings.DepartedCapacity) Registry.Remove(Departed.DeleteFirst().VehicleId);
        return null;
    }
}
