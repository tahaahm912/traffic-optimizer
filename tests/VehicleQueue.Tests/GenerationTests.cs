using VehicleQueue.Models;
using VehicleQueue.Services;
using static VehicleQueue.Tests.Harness;

namespace VehicleQueue.Tests;

public static class GenerationTests
{
    static TrafficEngine Fresh() { TrafficEngine e = new TrafficEngine(); e.LoadSampleData(); return e; }

    public static void Run()
    {
        Test("sample data starts with the same counts as the original project", () =>
        {
            TrafficEngine e = Fresh();
            int[] expected = { 52, 38, 27, 61, 18, 9 };
            for (int i = 0; i < expected.Length; i++) Eq(expected[i], e.Roads[i].VehicleCount, "road " + (i + 1));
            Eq(205, e.Vehicles.Count, "total vehicles");
        });

        Test("road counts always equal the real queue lengths", () =>
        {
            TrafficEngine e = Fresh();
            e.Step(); e.Step();
            for (int i = 0; i < e.Roads.Count; i++) Eq(e.QueueLength(e.Roads[i].Id, Lanes.Main), e.Roads[i].VehicleCount, "road " + e.Roads[i].Id);
        });

        Test("generate adds vehicles at the back with automatic IDs", () =>
        {
            TrafficEngine e = Fresh();
            int before = e.Roads[5].VehicleCount;
            Eq(4, e.Generate(6, 4), "added");
            e.SyncRoads();
            Eq(before + 4, e.Roads[5].VehicleCount, "count");
            VehicleRecord[] q = e.QueueOf(6, Lanes.Main);
            True(q[q.Length - 1].Generated && q[q.Length - 1].WaitSeconds == 0, "last vehicle is new and has not waited");
            True(q[q.Length - 1].VehicleId.StartsWith("V-"), "automatic id");
        });

        Test("generated vehicles are never emergency vehicles and IDs are unique", () =>
        {
            TrafficEngine e = Fresh();
            e.Generate(1, 20);
            VehicleRecord[] all = e.Vehicles.ToArray();
            for (int i = 0; i < all.Length; i++)
            {
                True(!all[i].IsEmergency && all[i].Lane == Lanes.Main, "ordinary " + all[i].VehicleId);
                for (int j = 0; j < i; j++) True(all[i].VehicleId != all[j].VehicleId, "duplicate " + all[i].VehicleId);
            }
        });

        Test("a full queue stops generation", () =>
        {
            TrafficEngine e = Fresh();
            e.Settings.QueueCapacity = 60;
            Eq(8, e.Generate(1, 20), "road 1 had 52, room for 8");
            e.SyncRoads();
            Eq(60, e.Roads[0].VehicleCount, "count");
        });

        Test("same seed gives the same steps", () =>
        {
            TrafficEngine a = Fresh(), b = Fresh();
            for (int i = 0; i < 5; i++) { a.Step(); b.Step(); }
            for (int i = 0; i < a.Roads.Count; i++) Eq(a.Roads[i].VehicleCount, b.Roads[i].VehicleCount, "road " + (i + 1));
        });
    }
}
