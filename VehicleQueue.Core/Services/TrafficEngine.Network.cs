using VehicleQueue.Arrays;
using VehicleQueue.Models;

namespace VehicleQueue.Services;


/// <summary>Module 1: road and intersection CRUD plus the weighted road-network graph.</summary>
public sealed partial class TrafficEngine
{
    public FixedArray<IntersectionRecord> Intersections = new FixedArray<IntersectionRecord>(DefaultCapacity);
    public FixedArray<RoadConnection> Connections = new FixedArray<RoadConnection>(DefaultCapacity * 2);

    public IntersectionRecord? FindIntersection(int id)
    {
        int i = Intersections.IndexOf(x => x.Id == id);
        return i < 0 ? null : Intersections[i];
    }

    public RoadConnection? FindConnection(int roadId)
    {
        int i = Connections.IndexOf(x => x.RoadId == roadId);
        return i < 0 ? null : Connections[i];
    }

    public int NextRoadId() => Roads.Count == 0 ? 1 : Roads.ToArray().Max(x => x.Id) + 1;
    public int NextIntersectionId() => Intersections.Count == 0 ? 1 : Intersections.ToArray().Max(x => x.Id) + 1;

    public Road AddRoad(string? name, int threshold, int lengthMeters)
    {
        string clean = (name ?? "").Trim();
        if (clean.Length == 0 || clean.Length > 80) throw new ArgumentException("Road name is required (maximum 80 characters).");
        if (Roads.ToArray().Any(x => string.Equals(x.Name, clean, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("A road with this name already exists.");
        if (threshold < 1 || threshold > 1000) throw new ArgumentException("Threshold must be between 1 and 1000 vehicles.");
        if (lengthMeters < 50 || lengthMeters > 50000) throw new ArgumentException("Road length must be between 50 and 50000 metres.");
        if (Roads.IsFull) Roads.Resize(Roads.Capacity * 2);
        Road road = new Road { Id = NextRoadId(), Name = clean, Threshold = threshold, LengthMeters = lengthMeters, CurrentGreen = Settings.DefaultGreen, LastUpdate = DateTime.Now };
        Roads.Add(road);
        EnsureSignals();
        SyncRoads(false);
        Log(road.Id, "Road", $"Road '{road.Name}' created");
        Dirty = true;
        return road;
    }

    public Road UpdateRoad(int id, string? name, int threshold, int lengthMeters)
    {
        Road road = FindRoad(id) ?? throw new KeyNotFoundException($"No road with ID {id}.");
        string clean = (name ?? "").Trim();
        if (clean.Length == 0 || clean.Length > 80) throw new ArgumentException("Road name is required (maximum 80 characters).");
        if (Roads.ToArray().Any(x => x.Id != id && string.Equals(x.Name, clean, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("A road with this name already exists.");
        if (threshold < 1 || threshold > 1000) throw new ArgumentException("Threshold must be between 1 and 1000 vehicles.");
        if (lengthMeters < 50 || lengthMeters > 50000) throw new ArgumentException("Road length must be between 50 and 50000 metres.");
        road.Name = clean; road.Threshold = threshold; road.LengthMeters = lengthMeters;
        SyncRoads(false);
        Log(id, "Road", $"Road '{road.Name}' updated");
        Dirty = true;
        return road;
    }

    public void RemoveRoad(int id)
    {
        int index = FindRoadIndex(id);
        if (index < 0) throw new KeyNotFoundException($"No road with ID {id}.");
        if (Roads.Count <= 1) throw new InvalidOperationException("At least one road must remain in the traffic system.");
        Road road = Roads[index];
        for (int i = Vehicles.Count - 1; i >= 0; i--)
            if (Vehicles.GetAt(i).RoadId == id) Depart(Vehicles.DeleteAt(i), VehicleStatus.Removed, "Removed together with its road");
        Roads.RemoveAt(index);
        for (int i = Connections.Count - 1; i >= 0; i--) if (Connections[i].RoadId == id) Connections.RemoveAt(i);
        int signalIndex = Signals.IndexOf(x => x.RoadId == id);
        if (signalIndex >= 0) Signals.RemoveAt(signalIndex);
        if (Emergency?.RoadId == id) Emergency = null;
        if (Control.HoldRoadId == id) { Control.Mode = "Auto"; Control.HoldRoadId = 0; }
        EnsureSignals(); SyncRoads(false);
        Log(0, "Road", $"Road '{road.Name}' deleted with its vehicles and graph connection");
        Dirty = true;
    }

    public IntersectionRecord AddIntersection(string? name, string? location, string? notes)
    {
        string clean = (name ?? "").Trim();
        if (clean.Length == 0 || clean.Length > 80) throw new ArgumentException("Intersection name is required (maximum 80 characters).");
        if (Intersections.ToArray().Any(x => string.Equals(x.Name, clean, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("An intersection with this name already exists.");
        if (Intersections.IsFull) Intersections.Resize(Intersections.Capacity * 2);
        IntersectionRecord item = new() { Id = NextIntersectionId(), Name = clean, Location = CleanText(location, 120, "Location"), Notes = CleanText(notes, 250, "Notes") };
        Intersections.Add(item); Log(0, "Intersection", $"Intersection '{item.Name}' created"); Dirty = true; return item;
    }

    public IntersectionRecord UpdateIntersection(int id, string? name, string? location, string? notes)
    {
        IntersectionRecord item = FindIntersection(id) ?? throw new KeyNotFoundException($"No intersection with ID {id}.");
        string clean = (name ?? "").Trim();
        if (clean.Length == 0 || clean.Length > 80) throw new ArgumentException("Intersection name is required (maximum 80 characters).");
        if (Intersections.ToArray().Any(x => x.Id != id && string.Equals(x.Name, clean, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("An intersection with this name already exists.");
        item.Name = clean; item.Location = CleanText(location, 120, "Location"); item.Notes = CleanText(notes, 250, "Notes");
        Log(0, "Intersection", $"Intersection '{item.Name}' updated"); Dirty = true; return item;
    }

    public void RemoveIntersection(int id)
    {
        int index = Intersections.IndexOf(x => x.Id == id);
        if (index < 0) throw new KeyNotFoundException($"No intersection with ID {id}.");
        string name = Intersections[index].Name;
        for (int i = Connections.Count - 1; i >= 0; i--) if (Connections[i].FromIntersectionId == id || Connections[i].ToIntersectionId == id) Connections.RemoveAt(i);
        Intersections.RemoveAt(index); Log(0, "Intersection", $"Intersection '{name}' deleted; connected road links removed"); Dirty = true;
    }

    public RoadConnection ConnectRoad(int roadId, int fromId, int toId, double distanceKm, double weight)
    {
        if (FindRoad(roadId) == null) throw new KeyNotFoundException($"No road with ID {roadId}.");
        if (FindIntersection(fromId) == null || FindIntersection(toId) == null) throw new KeyNotFoundException("Both endpoint intersections must exist.");
        if (fromId == toId) throw new ArgumentException("A road must connect two different intersections.");
        if (!double.IsFinite(distanceKm) || distanceKm <= 0 || distanceKm > 1000) throw new ArgumentException("Distance must be greater than 0 and at most 1000 km.");
        if (!double.IsFinite(weight) || weight <= 0 || weight > 1000000) throw new ArgumentException("Weight must be greater than 0 and at most 1000000.");
        RoadConnection? existing = FindConnection(roadId);
        RoadConnection edge = existing ?? new RoadConnection { RoadId = roadId };
        edge.FromIntersectionId = fromId; edge.ToIntersectionId = toId; edge.DistanceKm = distanceKm; edge.Weight = weight;
        if (existing == null) { if (Connections.IsFull) Connections.Resize(Connections.Capacity * 2); Connections.Add(edge); }
        Log(roadId, "Graph", $"Road {roadId} connected: intersection {fromId} <-> {toId}, {distanceKm:0.###} km, weight {weight:0.###}"); Dirty = true; return edge;
    }

    public void DisconnectRoad(int roadId)
    {
        int index = Connections.IndexOf(x => x.RoadId == roadId);
        if (index < 0) throw new KeyNotFoundException($"Road {roadId} is not connected to the graph.");
        Connections.RemoveAt(index); Log(roadId, "Graph", $"Road {roadId} disconnected from intersections"); Dirty = true;
    }

    public void SetRoadBlocked(int roadId, bool blocked)
    {
        Road road = FindRoad(roadId) ?? throw new KeyNotFoundException($"No road with ID {roadId}.");
        if (road.IsBlocked == blocked) throw new InvalidOperationException(blocked ? "Road is already blocked." : "Road is already unblocked.");
        road.IsBlocked = blocked; Log(roadId, "Road", $"Road '{road.Name}' {(blocked ? "blocked" : "unblocked")}"); Dirty = true;
    }

    public RoadNetworkData NetworkSnapshot() => new() { Intersections = Intersections.ToArray(), Connections = Connections.ToArray() };

    public void LoadNetwork(RoadNetworkData? data)
    {
        Intersections = FixedArray<IntersectionRecord>.FromValues(data?.Intersections ?? Array.Empty<IntersectionRecord>(), Math.Max(DefaultCapacity, data?.Intersections?.Length ?? 0));
        RoadConnection[] valid = (data?.Connections ?? Array.Empty<RoadConnection>()).Where(x => FindRoad(x.RoadId) != null && FindIntersection(x.FromIntersectionId) != null && FindIntersection(x.ToIntersectionId) != null && x.FromIntersectionId != x.ToIntersectionId && double.IsFinite(x.DistanceKm) && x.DistanceKm > 0 && double.IsFinite(x.Weight) && x.Weight > 0).GroupBy(x => x.RoadId).Select(g => g.First()).ToArray();
        Connections = FixedArray<RoadConnection>.FromValues(valid, Math.Max(DefaultCapacity * 2, valid.Length));
    }

    public void CreateSampleNetworkIfEmpty()
    {
        if (Intersections.Count > 0) return;
        string[] names = { "Central Junction", "University Junction", "Market Junction", "Canal Junction" };
        for (int i = 0; i < names.Length; i++) Intersections.Add(new IntersectionRecord { Id = i + 1, Name = names[i], Location = "Sample network" });
        int[] from = { 1, 1, 2, 2, 3, 4 }; int[] to = { 2, 3, 3, 4, 4, 1 };
        for (int i = 0; i < Roads.Count; i++) Connections.Add(new RoadConnection { RoadId = Roads[i].Id, FromIntersectionId = from[i % from.Length], ToIntersectionId = to[i % to.Length], DistanceKm = Math.Max(0.1, Roads[i].LengthMeters / 1000.0), Weight = Math.Max(1, Roads[i].LengthMeters / 1000.0) });
        Dirty = true;
    }

    private static string CleanText(string? value, int max, string label)
    {
        string clean = (value ?? "").Trim();
        if (clean.Length > max) throw new ArgumentException($"{label} can be at most {max} characters.");
        return clean;
    }
}
