using VehicleQueue.Models;
using VehicleQueue.Persistence;
using VehicleQueue.Services;
using static VehicleQueue.Tests.Harness;

namespace VehicleQueue.Tests;

public static class SignalTests
{
    static TrafficEngine Fresh() { TrafficEngine e = new TrafficEngine(); e.LoadSampleData(); return e; }

    public static void Run()
    {
        Test("every road has one signal, automatic mode, default timing", () =>
        {
            TrafficEngine e = Fresh();
            Eq(e.Roads.Count, e.Signals.Count, "signals");
            for (int i = 0; i < e.Roads.Count; i++) { Eq(e.Roads[i].Id, e.Signals[i].RoadId, "order"); Eq(2, e.Signals[i].YellowSeconds, "yellow"); Eq(20, e.Roads[i].CurrentGreen, "green"); }
            Eq("Auto", e.Control.Mode, "mode");
        });

        Test("a timing is saved on the road and the signal", () =>
        {
            TrafficEngine e = Fresh();
            e.SetTiming(2, 35, 4);
            Eq(35, e.FindRoad(2)!.CurrentGreen, "green"); Eq(4, e.FindSignal(2)!.YellowSeconds, "yellow");
            Eq(20, e.FindRoad(1)!.CurrentGreen, "other road untouched");
        });

        Test("timings outside the limits are refused", () =>
        {
            TrafficEngine e = Fresh();
            Throws<ArgumentException>(() => e.SetTiming(1, 4, 2), "green 4");
            Throws<ArgumentException>(() => e.SetTiming(1, 121, 2), "green 121");
            Throws<ArgumentException>(() => e.SetTiming(1, 20, 0), "yellow 0");
            Throws<ArgumentException>(() => e.SetTiming(1, 20, 11), "yellow 11");
            Throws<ArgumentException>(() => e.SetTiming(1, 10, 6), "yellow above half the green");
            Throws<KeyNotFoundException>(() => e.SetTiming(99, 20, 2), "unknown road");
            Eq(20, e.FindRoad(1)!.CurrentGreen, "nothing changed");
        });

        Test("one timing for all signals", () =>
        {
            TrafficEngine e = Fresh();
            e.SetTimingAll(15, 3);
            for (int i = 0; i < e.Roads.Count; i++) { Eq(15, e.Roads[i].CurrentGreen, "green"); Eq(3, e.Signals[i].YellowSeconds, "yellow"); }
        });

        Test("cycle length is the green times plus an all-red gap each", () =>
        {
            TrafficEngine e = Fresh();
            Eq(4 * (20 + 1), e.CycleSeconds(new[] { 1, 2, 3, 4 }), "four roads");
            e.SetTiming(1, 30, 2);
            Eq(30 + 1 + 3 * 21, e.CycleSeconds(new[] { 1, 2, 3, 4 }), "after change");
        });

        Test("the generator's departures follow the signal's green time", () =>
        {
            TrafficEngine e = Fresh();
            e.Settings.MaxArrivals = 0; e.Settings.MaxDepartures = 0;
            e.SetTiming(1, 60, 2);                                  // 60 s of green = 3 vehicles per step, 20 s = 1
            int before1 = e.QueueLength(1, Lanes.Main), before2 = e.QueueLength(2, Lanes.Main);
            e.Step();
            Eq(before1 - 3, e.QueueLength(1, Lanes.Main), "road 1");
            Eq(before2 - 1, e.QueueLength(2, Lanes.Main), "road 2");
        });

        Test("control: hold green, all red, back to automatic", () =>
        {
            TrafficEngine e = Fresh();
            e.HoldGreen(3);
            Eq("Manual", e.Control.Mode, "mode"); Eq(3, e.Control.HoldRoadId, "held road");
            e.HoldAllRed();
            Eq("Manual", e.Control.Mode, "mode"); Eq(0, e.Control.HoldRoadId, "all red");
            True(e.ReleaseToAuto(), "released");
            Eq("Auto", e.Control.Mode, "mode");
            True(!e.ReleaseToAuto(), "already automatic");
            Throws<KeyNotFoundException>(() => e.HoldGreen(42), "unknown road");
        });

        Test("signal information is checked and kept", () =>
        {
            TrafficEngine e = Fresh();
            e.SetSignalInfo(1, "Main Blvd north stop line", "2024-03-14", "LED heads");
            SignalRecord s = e.FindSignal(1)!;
            Eq("Main Blvd north stop line", s.Location, "location"); Eq("2024-03-14", s.Installed, "date"); Eq("LED heads", s.Notes, "notes");
            Throws<ArgumentException>(() => e.SetSignalInfo(1, "  ", "", ""), "empty location");
            Throws<ArgumentException>(() => e.SetSignalInfo(1, "x", "14/03/2024", ""), "bad date format");
            Throws<ArgumentException>(() => e.SetSignalInfo(1, "x", "2999-01-01", ""), "future date");
            Throws<ArgumentException>(() => e.SetSignalInfo(1, new string('a', 81), "", ""), "long location");
        });

        Test("reported lamp colours are remembered and green changes are counted", () =>
        {
            TrafficEngine e = Fresh();
            True(e.ReportState(1, "Green"), "changed"); Eq(1, e.FindSignal(1)!.SwitchCount, "count");
            True(!e.ReportState(1, "green"), "same colour again changes nothing"); Eq(1, e.FindSignal(1)!.SwitchCount, "count");
            e.ReportState(1, "Yellow"); e.ReportState(1, "Red"); e.ReportState(1, "Green");
            Eq(2, e.FindSignal(1)!.SwitchCount, "second green");
            Throws<ArgumentException>(() => e.ReportState(1, "Purple"), "bad colour");
            True(!e.ReportState(77, "Green"), "unknown road ignored");
        });

        Test("signals, timing and control survive a save and a load", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "vq-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                TrafficEngine a = Fresh();
                a.SetTiming(2, 40, 3); a.SetSignalInfo(2, "Uni Rd and Canal Rd", "2023-05-01", "note"); a.ReportState(2, "Green"); a.HoldGreen(2);
                new DataStore(root).Save(a);
                TrafficEngine b = new TrafficEngine();
                new DataStore(root).Load(b);
                Eq(40, b.FindRoad(2)!.CurrentGreen, "green"); Eq(3, b.FindSignal(2)!.YellowSeconds, "yellow");
                Eq("Uni Rd and Canal Rd", b.FindSignal(2)!.Location, "location"); Eq(1, b.FindSignal(2)!.SwitchCount, "switches");
                Eq("Manual", b.Control.Mode, "mode"); Eq(2, b.Control.HoldRoadId, "held");
                Eq("Off", b.FindSignal(2)!.State, "lamp colour is unknown until the junction reports");
            }
            finally { Directory.Delete(root, true); }
        });

        Test("a corrupt signals file is backed up and replaced by default signals", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "vq-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                new DataStore(root).Save(Fresh());
                File.WriteAllText(Path.Combine(root, "data", "signals.json"), "{ not json");
                TrafficEngine b = new TrafficEngine();
                DataStore store = new DataStore(root);
                store.Load(b);
                Eq(6, b.Signals.Count, "default signals"); Eq("Auto", b.Control.Mode, "mode");
                True(Directory.GetFiles(Path.Combine(root, "data"), "signals.json.bad-*").Length == 1, "backup kept");
            }
            finally { Directory.Delete(root, true); }
        });

        Test("an older data folder without signals or road lengths still loads", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "vq-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                new DataStore(root).Save(Fresh());
                File.Delete(Path.Combine(root, "data", "signals.json")); File.Delete(Path.Combine(root, "data", "density.json"));
                string roads = File.ReadAllText(Path.Combine(root, "data", "roads.json"));
                File.WriteAllText(Path.Combine(root, "data", "roads.json"), System.Text.RegularExpressions.Regex.Replace(roads, "\"LengthMeters\":\\s*\\d+,?", ""));
                TrafficEngine b = new TrafficEngine();
                new DataStore(root).Load(b);
                Eq(6, b.Signals.Count, "signals created"); Eq(700, b.FindRoad(1)!.LengthMeters, "length filled in"); True(b.DensityLog.Count == 1, "first snapshot taken");
            }
            finally { Directory.Delete(root, true); }
        });
    }
}
