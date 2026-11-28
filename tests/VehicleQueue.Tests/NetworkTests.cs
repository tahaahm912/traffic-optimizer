using VehicleQueue.Models;
using VehicleQueue.Services;
using static VehicleQueue.Tests.Harness;

namespace VehicleQueue.Tests;

public static class NetworkTests
{
    public static void Run()
    {
        Test("roads can be created, updated and deleted without leaving stale module records", () =>
        {
            TrafficEngine e = new(); e.LoadSampleData();
            Road road = e.AddRoad("Test Avenue", 35, 900);
            Eq(7, road.Id, "new road ID");
            e.UpdateRoad(road.Id, "Test Avenue Extension", 45, 1200);
            Eq("Test Avenue Extension", e.FindRoad(road.Id)!.Name, "updated name");
            e.AddVehicle(new VehicleRecord { VehicleId = "NET-TEST", VehicleType = "Car", RoadId = road.Id });
            e.RemoveRoad(road.Id);
            True(e.FindRoad(road.Id) == null, "road removed");
            True(e.Vehicles.FindIndex(x => x.VehicleId == "NET-TEST") < 0, "vehicles removed");
            True(e.FindSignal(road.Id) == null && e.FindConnection(road.Id) == null, "signal and graph edge removed");
        });

        Test("intersections and weighted road connections form a graph", () =>
        {
            TrafficEngine e = new(); e.LoadSampleData();
            IntersectionRecord a = e.AddIntersection("Test A", "North", "");
            IntersectionRecord b = e.AddIntersection("Test B", "South", "");
            RoadConnection c = e.ConnectRoad(1, a.Id, b.Id, 2.5, 4.0);
            Eq(2.5, c.DistanceKm, "distance"); Eq(4.0, c.Weight, "weight");
            e.ConnectRoad(1, b.Id, a.Id, 3.0, 2.0);
            Eq(1, e.Connections.Count, "one connection per road");
            Eq(2.0, e.FindConnection(1)!.Weight, "connection updated");
            e.RemoveIntersection(a.Id);
            True(e.FindConnection(1) == null, "attached edge removed");
        });

        Test("blocked roads reject manual and generated arrivals and stop automatic arrivals", () =>
        {
            TrafficEngine e = new(); e.LoadSampleData();
            int before = e.QueueLength(1, Lanes.Main);
            e.SetRoadBlocked(1, true);
            Throws<InvalidOperationException>(() => e.Generate(1, 1), "generate on blocked road");
            Throws<InvalidOperationException>(() => e.AddVehicle(new VehicleRecord { VehicleId = "BLOCKED-1", VehicleType = "Car", RoadId = 1 }), "manual arrival on blocked road");
            e.Step();
            True(e.QueueLength(1, Lanes.Main) <= before, "blocked road did not accept arrivals");
            e.SetRoadBlocked(1, false);
            True(!e.FindRoad(1)!.IsBlocked, "road reopened");
        });
    }
}
