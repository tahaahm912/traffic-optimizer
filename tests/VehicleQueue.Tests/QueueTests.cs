using VehicleQueue.Models;
using VehicleQueue.Services;
using static VehicleQueue.Tests.Harness;

namespace VehicleQueue.Tests;

public static class QueueTests
{
    static TrafficEngine Fresh() { TrafficEngine e = new TrafficEngine(); e.LoadSampleData(); return e; }
    static VehicleRecord Car(string id, int road, int wait = 0) => new VehicleRecord { VehicleId = id, VehicleType = "Car", RoadId = road, WaitSeconds = wait };

    public static void Run()
    {
        Test("a vehicle added by hand joins the back of its road's queue", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(Car("MANUAL-1", 3));
            VehicleRecord[] q = e.QueueOf(3, Lanes.Main);
            Eq("MANUAL-1", q[q.Length - 1].VehicleId, "last in line");
            Eq(28, e.Roads[2].VehicleCount, "count");
            True(!q[q.Length - 1].Generated, "marked as added by hand");
        });

        Test("a vehicle can join the front of the queue", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(Car("FRONT-1", 3), true);
            Eq("FRONT-1", e.QueueOf(3, Lanes.Main)[0].VehicleId, "first in line");
            Eq(28, e.Roads[2].VehicleCount, "count");
        });

        Test("a blank ID gets an automatic one", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord v = e.AddVehicle(Car("", 1));
            True(v.VehicleId.StartsWith("V-") && v.VehicleId.Length > 2, "id " + v.VehicleId);
        });

        Test("duplicate IDs are rejected, ignoring case", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(Car("DUP-1", 1));
            Throws<InvalidOperationException>(() => e.AddVehicle(Car("dup-1", 2)), "duplicate");
        });

        Test("an unknown road and a negative wait are rejected", () =>
        {
            TrafficEngine e = Fresh();
            Throws<KeyNotFoundException>(() => e.AddVehicle(Car("X-1", 99)), "road 99");
            Throws<ArgumentOutOfRangeException>(() => e.AddVehicle(Car("X-2", 1, -5)), "negative wait");
        });

        Test("the main lane refuses a vehicle when the queue is full", () =>
        {
            TrafficEngine e = Fresh();
            e.Settings.QueueCapacity = 52;
            Throws<InvalidOperationException>(() => e.AddVehicle(Car("FULL-1", 1)), "full queue");
            e.AddVehicle(Car("OK-1", 2));
        });

        Test("an ordinary vehicle cannot use the emergency lane", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord v = Car("LANE-1", 1); v.Lane = Lanes.Emergency;
            Throws<InvalidOperationException>(() => e.AddVehicle(v), "car in emergency lane");
        });

        Test("an emergency vehicle must use the emergency lane and does not change the queue count", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord bad = new VehicleRecord { VehicleId = "AMB-0", VehicleType = "Ambulance", RoadId = 2, Lane = Lanes.Main };
            Throws<InvalidOperationException>(() => e.AddVehicle(bad), "ambulance in main lane");
            VehicleRecord ok = e.AddVehicle(new VehicleRecord { VehicleId = "AMB-1", VehicleType = "Ambulance", RoadId = 2 });
            Eq(Lanes.Emergency, ok.Lane, "lane picked automatically");
            True(ok.IsEmergency, "flag");
            Eq(38, e.Roads[1].VehicleCount, "main lane count unchanged");
            Eq(1, e.QueueLength(2, Lanes.Emergency), "emergency lane count");
            True(e.Emergency != null && e.Emergency.RoadId == 2 && e.Emergency.VehicleId == "AMB-1", "emergency state");
        });

        Test("clearing the emergency removes the ambulance from the emergency lane", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(new VehicleRecord { VehicleId = "AMB-1", VehicleType = "Ambulance", RoadId = 2 });
            True(e.ClearEmergency(), "cleared");
            Eq(0, e.QueueLength(2, Lanes.Emergency), "emergency lane empty");
            True(e.Emergency == null, "state cleared");
            True(!e.ClearEmergency(), "second clear finds nothing");
        });

        Test("release lets vehicles leave from the front, first in first out", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord[] before = e.QueueOf(1, Lanes.Main);
            VehicleRecord[] gone = e.Release(1, Lanes.Main, 3);
            Eq(3, gone.Length, "released");
            for (int i = 0; i < 3; i++) Eq(before[i].VehicleId, gone[i].VehicleId, "order " + i);
            Eq(before[3].VehicleId, e.QueueOf(1, Lanes.Main)[0].VehicleId, "next in line");
            Eq(49, e.Roads[0].VehicleCount, "count");
        });

        Test("releasing more than the queue holds empties it, and an empty queue is an error", () =>
        {
            TrafficEngine e = Fresh();
            Eq(9, e.Release(6, Lanes.Main, 50).Length, "all nine leave");
            Eq(0, e.Roads[5].VehicleCount, "count");
            Throws<InvalidOperationException>(() => e.Release(6, Lanes.Main, 1), "empty queue");
        });

        Test("removing a vehicle takes it out of its queue", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(Car("GONE-1", 4));
            e.RemoveVehicle("gone-1");
            Eq(61, e.Roads[3].VehicleCount, "count back to normal");
            Throws<KeyNotFoundException>(() => e.RemoveVehicle("GONE-1"), "already removed");
        });

        Test("the vehicle list keeps correct links after many changes", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(Car("A", 1), true); e.AddVehicle(Car("B", 2)); e.Release(1, Lanes.Main, 5); e.RemoveVehicle("B"); e.Step(); e.Step();
            True(e.Vehicles.CheckLinks(), "links");
            Eq(e.Vehicles.Count, e.Vehicles.ToArray().Length, "count");
        });

        Test("congestion level follows the queue", () =>
        {
            TrafficEngine e = Fresh();
            Eq(CongestionLevel.High, e.Roads[0].Level, "52 of 60");
            e.Release(1, Lanes.Main, 40);
            Eq(CongestionLevel.Low, e.Roads[0].Level, "12 of 60");
        });
    }
}
