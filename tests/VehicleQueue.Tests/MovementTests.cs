using VehicleQueue.Models;
using VehicleQueue.Services;
using static VehicleQueue.Tests.Harness;

namespace VehicleQueue.Tests;

public static class MovementTests
{
    static TrafficEngine Fresh() { TrafficEngine e = new TrafficEngine(); e.LoadSampleData(); return e; }

    public static void Run()
    {
        Test("sample queues start with the longest wait at the front", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord[] q = e.QueueOf(1, Lanes.Main);
            Eq(85, q[0].WaitSeconds, "front");
            True(q[q.Length - 1].WaitSeconds < q[0].WaitSeconds, "back has waited less");
            for (int i = 1; i < q.Length; i++) True(q[i].WaitSeconds <= q[i - 1].WaitSeconds, "never longer behind");
        });

        Test("a step makes vehicles that stay in line wait longer", () =>
        {
            TrafficEngine e = Fresh();
            e.Settings.MaxDepartures = 0; e.Settings.MaxArrivals = 0;
            for (int i = 0; i < e.Roads.Count; i++) e.Roads[i].CurrentGreen = 0;
            int first = e.QueueOf(1, Lanes.Main)[0].WaitSeconds;
            e.Step();
            Eq(first + e.Settings.StepSeconds, e.QueueOf(1, Lanes.Main)[0].WaitSeconds, "front vehicle");
        });

        Test("departures come from the front and new arrivals have not waited yet", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord front = e.QueueOf(4, Lanes.Main)[0];
            e.Settings.MaxDepartures = 9; e.Settings.MaxArrivals = 12;
            int guard = 0;
            while (e.Vehicles.FindIndex(x => x.VehicleId == front.VehicleId) >= 0 && guard++ < 20) e.Step();
            True(e.Vehicles.FindIndex(x => x.VehicleId == front.VehicleId) < 0, "the front vehicle eventually leaves");
            VehicleRecord[] all = e.Vehicles.ToArray();
            int fresh = 0;
            for (int i = 0; i < all.Length; i++) if (all[i].Generated && all[i].WaitSeconds == 0) fresh++;
            True(fresh > 0, "arrivals from the last step have a zero wait");
        });

        Test("a step never pushes a queue past its capacity", () =>
        {
            TrafficEngine e = Fresh();
            e.Settings.QueueCapacity = 70; e.Settings.MaxArrivals = 100; e.Settings.MaxDepartures = 0;
            for (int i = 0; i < e.Roads.Count; i++) e.Roads[i].CurrentGreen = 0;
            StepResult r = e.Step();
            for (int i = 0; i < e.Roads.Count; i++) True(e.Roads[i].VehicleCount <= 70, "road " + e.Roads[i].Id);
            True(r.TurnedAway > 0, "some arrivals were turned away");
        });

        Test("a step does not touch the emergency lane", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(new VehicleRecord { VehicleId = "AMB-1", VehicleType = "Ambulance", RoadId = 3 });
            for (int i = 0; i < 5; i++) e.Step();
            Eq(1, e.QueueLength(3, Lanes.Emergency), "ambulance still in its lane");
        });

        Test("road average wait matches its queue", () =>
        {
            TrafficEngine e = Fresh();
            e.Step();
            for (int i = 0; i < e.Roads.Count; i++)
            {
                VehicleRecord[] q = e.QueueOf(e.Roads[i].Id, Lanes.Main);
                long sum = 0; for (int k = 0; k < q.Length; k++) sum += q[k].WaitSeconds;
                Eq(q.Length == 0 ? 0 : (int)(sum / q.Length), e.Roads[i].WaitSeconds, "road " + e.Roads[i].Id);
            }
        });

        Test("reset goes back to the sample data", () =>
        {
            TrafficEngine e = Fresh();
            e.Step(); e.Step(); e.AddVehicle(new VehicleRecord { VehicleId = "AMB-1", VehicleType = "Ambulance", RoadId = 1 });
            e.ResetSimulation();
            Eq(205, e.Vehicles.Count, "vehicles");
            Eq(0, e.StepNumber, "step");
            True(e.Emergency == null, "no emergency");
            Eq("V-0001", e.Vehicles.GetAt(0).VehicleId, "ids start again");
        });
    }
}
