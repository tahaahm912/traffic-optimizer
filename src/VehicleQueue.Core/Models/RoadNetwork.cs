namespace VehicleQueue.Models;

/// <summary>A named junction in the road network graph.</summary>
public sealed class IntersectionRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Location { get; set; } = "";
    public string Notes { get; set; } = "";
}

/// <summary>A weighted undirected graph edge. One road connects two intersections.</summary>
public sealed class RoadConnection
{
    public int RoadId { get; set; }
    public int FromIntersectionId { get; set; }
    public int ToIntersectionId { get; set; }
    public double DistanceKm { get; set; }
    public double Weight { get; set; }
}

public sealed class RoadNetworkData
{
    public IntersectionRecord[] Intersections { get; set; } = Array.Empty<IntersectionRecord>();
    public RoadConnection[] Connections { get; set; } = Array.Empty<RoadConnection>();
}
