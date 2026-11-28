using VehicleQueue.Models;
using VehicleQueue.Services;
using static VehicleQueue.Tests.Harness;

namespace VehicleQueue.Tests;

public static class DensityTests
{
    static TrafficEngine Fresh() { TrafficEngine e = new TrafficEngine(); e.LoadSampleData(); return e; }
    static RoadDensity Of(TrafficEngine e, int id) { foreach (RoadDensity d in e.ComputeDensity()) if (d.Road.Id == id) return d; throw new Exception("no road"); }

    public static void Run()
    {
        Test("vehicle counts match the queues and the road records", () =>
        {
            TrafficEngine e = Fresh();
            foreach (RoadDensity d in e.ComputeDensity())
            {
                Eq(e.QueueLength(d.Road.Id, Lanes.Main), d.MainCount, "road " + d.Road.Id);
                Eq(d.Road.VehicleCount, d.MainCount, "record " + d.Road.Id);
                Eq(d.MainCount, d.Cars + d.Bikes + d.Buses + d.Trucks, "types add up " + d.Road.Id);
            }
        });

        Test("density per km and percent of threshold", () =>
        {
            TrafficEngine e = Fresh();
            RoadDensity d = Of(e, 1);                       // 52 vehicles, 700 m, threshold 60
            Eq(74.3, d.DensityPerKm, "per km"); Eq(86, d.Occupancy, "percent");
        });

        Test("classification at the boundaries (40% and 80% of the threshold)", () =>
        {
            Eq(CongestionLevel.Low, TrafficRules.Classify(23, 60), "23/60");
            Eq(CongestionLevel.Medium, TrafficRules.Classify(24, 60), "24/60 = 40%");
            Eq(CongestionLevel.Medium, TrafficRules.Classify(47, 60), "47/60");
            Eq(CongestionLevel.High, TrafficRules.Classify(48, 60), "48/60 = 80%");
            TrafficEngine e = Fresh();
            Eq(CongestionLevel.Low, e.FindRoad(6)!.Level, "Industrial Road"); Eq(CongestionLevel.Medium, e.FindRoad(3)!.Level, "Market Street"); Eq(CongestionLevel.High, e.FindRoad(4)!.Level, "Canal Road");
        });

        Test("queue length adds vehicle lengths and gaps", () =>
        {
            TrafficEngine e = new TrafficEngine(); e.LoadSampleData();
            e.Vehicles.Clear(); e.SyncRoads(false);
            e.AddVehicle(new VehicleRecord { VehicleId = "A", VehicleType = "Car", RoadId = 1 });     // 4.5
            e.AddVehicle(new VehicleRecord { VehicleId = "B", VehicleType = "Bus", RoadId = 1 });     // 12
            e.AddVehicle(new VehicleRecord { VehicleId = "C", VehicleType = "Bike", RoadId = 1 });    // 2
            Eq(4.5 + 12 + 2 + 2 * 1.5, Of(e, 1).QueueLengthM, "metres");
            Eq(0.0, Of(e, 2).QueueLengthM, "empty road");
        });

        Test("waiting times: average, longest and vehicles waiting over 60 s", () =>
        {
            TrafficEngine e = new TrafficEngine(); e.LoadSampleData();
            e.Vehicles.Clear(); e.SyncRoads(false);
            e.AddVehicle(new VehicleRecord { VehicleId = "A", VehicleType = "Car", RoadId = 1, WaitSeconds = 90 });
            e.AddVehicle(new VehicleRecord { VehicleId = "B", VehicleType = "Car", RoadId = 1, WaitSeconds = 30 });
            e.AddVehicle(new VehicleRecord { VehicleId = "C", VehicleType = "Car", RoadId = 1, WaitSeconds = 61 });
            RoadDensity d = Of(e, 1);
            Eq(60, d.AvgWait, "average (181/3)"); Eq(90, d.MaxWait, "longest"); Eq(2, d.LongWaiters, "over 60 s");
            e.Step();
        });

        Test("the emergency lane is counted separately and not in the queue", () =>
        {
            TrafficEngine e = Fresh();
            int before = Of(e, 2).MainCount;
            e.AddVehicle(new VehicleRecord { VehicleId = "AMB-1", VehicleType = "Ambulance", RoadId = 2 });
            RoadDensity d = Of(e, 2);
            Eq(before, d.MainCount, "main"); Eq(1, d.EmergencyCount, "emergency");
        });

        Test("congested roads are the HIGH ones, most crowded first", () =>
        {
            TrafficEngine e = Fresh();
            RoadDensity[] hot = e.CongestedRoads(e.ComputeDensity());
            Eq(2, hot.Length, "count"); Eq(4, hot[0].Road.Id, "Canal Road (87%)"); Eq(1, hot[1].Road.Id, "Main Boulevard (86%)");
            RoadDensity[] all = e.RankByDensity(e.ComputeDensity());
            for (int i = 1; i < all.Length; i++) True(all[i - 1].Occupancy >= all[i].Occupancy, "ranking is in order");
        });

        Test("changing the threshold or the length recalculates the levels", () =>
        {
            TrafficEngine e = Fresh();
            e.SetRoadLimits(6, 10, 1000);                   // 9 vehicles of 10 = 90%
            Eq(CongestionLevel.High, e.FindRoad(6)!.Level, "level"); Eq(9.0, Of(e, 6).DensityPerKm, "per km on 1000 m");
            Throws<ArgumentException>(() => e.SetRoadLimits(6, 0, 500), "threshold 0");
            Throws<ArgumentException>(() => e.SetRoadLimits(6, 10, 10), "length 10 m");
            Throws<KeyNotFoundException>(() => e.SetRoadLimits(99, 10, 500), "unknown road");
        });

        Test("every simulation step saves a snapshot, and the history is a ring", () =>
        {
            TrafficEngine e = Fresh();
            Eq(1, e.DensityLog.Count, "baseline snapshot");
            e.Settings.DensityHistoryCapacity = 3;
            for (int i = 0; i < 5; i++) e.Step();
            Eq(3, e.DensityLog.Count, "only the latest 3 are kept");
            DensitySnapshot[] snaps = e.DensityLog.ToArray();
            Eq(3, snaps[0].Step, "oldest kept"); Eq(5, snaps[2].Step, "newest");
            True(e.DensityLog.CheckLinks(), "links are correct");
            Eq(e.Roads.Count, snaps[2].Roads.Length, "one sample per road");
            Eq(e.Roads[0].VehicleCount, snaps[2].Roads[0].Vehicles, "the sample matches the road now");
        });

        Test("reset starts the history again", () =>
        {
            TrafficEngine e = Fresh();
            for (int i = 0; i < 4; i++) e.Step();
            e.ResetSimulation();
            Eq(1, e.DensityLog.Count, "one baseline snapshot"); Eq(0, e.DensityLog.ToArray()[0].Step, "step 0");
            Eq("Auto", e.Control.Mode, "signals back to automatic");
        });
    }
}
