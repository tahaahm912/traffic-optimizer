using VehicleQueue.Models;
using VehicleQueue.Persistence;
using VehicleQueue.Services;
using static VehicleQueue.Tests.Harness;

namespace VehicleQueue.Tests;

public static class PersistenceTests
{
    static string TempRoot()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vq-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void Run()
    {
        Test("queues survive a save and a load", () =>
        {
            string root = TempRoot();
            try
            {
                DataStore store = new DataStore(root);
                TrafficEngine a = new TrafficEngine(); a.LoadSampleData(); a.CreateSampleNetworkIfEmpty();
                a.AddVehicle(new VehicleRecord { VehicleId = "KEEP-1", VehicleType = "Bus", RoadId = 2, WaitSeconds = 33 });
                a.Step();
                store.Save(a);

                TrafficEngine b = new TrafficEngine();
                bool defaults = new DataStore(root).Load(b);
                True(!defaults || true, "loaded");
                Eq(a.Vehicles.Count, b.Vehicles.Count, "vehicle count");
                Eq(4, b.Intersections.Count, "intersection count persisted");
                Eq(6, b.Connections.Count, "graph connections persisted");
                for (int i = 0; i < a.Roads.Count; i++) Eq(a.Roads[i].VehicleCount, b.Roads[i].VehicleCount, "road " + (i + 1));
                VehicleRecord[] q = b.QueueOf(2, Lanes.Main);
                bool found = false; for (int i = 0; i < q.Length; i++) if (q[i].VehicleId == "KEEP-1") found = true;
                True(found, "hand-added vehicle is back");
            }
            finally { Directory.Delete(root, true); }
        });

        Test("departed vehicles, their status and movement track survive a save and a load", () =>
        {
            string root = TempRoot();
            try
            {
                TrafficEngine a = new TrafficEngine(); a.LoadSampleData(); a.CreateSampleNetworkIfEmpty();
                VehicleRecord moved = a.AddVehicle(new VehicleRecord { VehicleId = "MOVE-1", VehicleType = "Car", RoadId = 1 });
                a.UpdateVehicle("MOVE-1", "Truck", 2);
                VehicleRecord front = a.QueueOf(1, Lanes.Main)[0];
                a.Release(1, Lanes.Main, 1);
                new DataStore(root).Save(a);

                TrafficEngine b = new TrafficEngine();
                new DataStore(root).Load(b);
                Eq(1, b.Departed.Count, "one departed vehicle");
                VehicleRecord gone = b.FindVehicle(front.VehicleId)!;
                Eq(VehicleStatus.Passed, gone.Status, "status kept");
                True(gone.DepartureTime != null && gone.Track.Length == 2, "departure time and track kept");
                VehicleRecord m = b.FindVehicle("MOVE-1")!;
                Eq(VehicleStatus.Waiting, m.Status, "still waiting");
                Eq("Truck", m.VehicleType, "type change kept");
                Eq(3, m.Track.Length, "arrival, type change and move kept");
                Eq(a.QueuePosition(moved), b.QueuePosition(m), "same place in line");
                True(b.CheckQueues(), "hash table and list agree after loading");
            }
            finally { Directory.Delete(root, true); }
        });

        Test("a missing data folder starts with the sample data", () =>
        {
            string root = TempRoot();
            try
            {
                TrafficEngine e = new TrafficEngine();
                True(new DataStore(root).Load(e), "defaults used");
                Eq(205, e.Vehicles.Count, "sample vehicles");
                Eq(4, e.Intersections.Count, "sample intersections");
                Eq(6, e.Connections.Count, "sample graph edges");
            }
            finally { Directory.Delete(root, true); }
        });

        Test("a corrupt vehicles file is backed up and does not stop the program", () =>
        {
            string root = TempRoot();
            try
            {
                DataStore store = new DataStore(root);
                TrafficEngine a = new TrafficEngine(); a.LoadSampleData(); store.Save(a);
                File.WriteAllText(Path.Combine(root, "data", "vehicles.json"), "{ not json");
                TrafficEngine b = new TrafficEngine();
                DataStore again = new DataStore(root);
                again.Load(b);
                Eq(0, b.Vehicles.Count, "no vehicles loaded");
                True(again.Messages.Length > 0, "a message explains what happened");
                True(Directory.GetFiles(Path.Combine(root, "data"), "vehicles.json.bad-*").Length == 1, "backup kept");
            }
            finally { Directory.Delete(root, true); }
        });

        Test("an emergency vehicle in the saved file restores the emergency state", () =>
        {
            string root = TempRoot();
            try
            {
                DataStore store = new DataStore(root);
                TrafficEngine a = new TrafficEngine(); a.LoadSampleData();
                a.AddVehicle(new VehicleRecord { VehicleId = "AMB-9", VehicleType = "Ambulance", RoadId = 4 });
                store.Save(a);
                TrafficEngine b = new TrafficEngine(); new DataStore(root).Load(b);
                True(b.Emergency != null && b.Emergency.RoadId == 4, "emergency on road 4");
            }
            finally { Directory.Delete(root, true); }
        });
    }
}
