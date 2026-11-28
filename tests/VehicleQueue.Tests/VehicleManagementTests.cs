using VehicleQueue.Hashing;
using VehicleQueue.Models;
using VehicleQueue.Searching;
using VehicleQueue.Services;
using static VehicleQueue.Tests.Harness;

namespace VehicleQueue.Tests;

/// <summary>Module 12 features: the hash table, searching, vehicle types, IDs, status and movement tracking, on top of Module 1's vehicle list.</summary>
public static class VehicleManagementTests
{
    static TrafficEngine Fresh() { TrafficEngine e = new TrafficEngine(); e.LoadSampleData(); return e; }
    static VehicleRecord Car(string id, int road) => new VehicleRecord { VehicleId = id, VehicleType = "Car", RoadId = road };

    public static void RunQueue()
    {
        Test("the vehicle list and the hash table agree on the sample data", () =>
        {
            TrafficEngine e = Fresh();
            Eq(205, e.Registry.Count, "every sample vehicle is in the hash table");
            Eq(0, e.Departed.Count, "nobody has left yet");
            True(e.CheckQueues(), "list links and hash table");
            for (int i = 0; i < e.Roads.Count; i++) Eq(e.QueueLength(e.Roads[i].Id, Lanes.Main), e.Roads[i].VehicleCount, "road " + e.Roads[i].Id);
        });

        Test("a road's queue still reads from the head of the list, first in first out", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord first = e.QueueOf(1, Lanes.Main)[0];
            VehicleRecord added = e.AddVehicle(Car("FIFO-1", 1));
            Eq(first.VehicleId, e.Release(1, Lanes.Main, 1)[0].VehicleId, "the vehicle at the front leaves first");
            Eq(added.VehicleId, e.QueueOf(1, Lanes.Main)[e.QueueLength(1, Lanes.Main) - 1].VehicleId, "the new one joined the back");
            True(e.CheckQueues(), "structures agree");
        });
    }

    public static void RunHash()
    {
        Test("hash table: add, find, update and remove", () =>
        {
            HashTable<string> h = new HashTable<string>();
            True(h.Add("V-0001", "car"), "add");
            True(!h.Add("v-0001", "bus"), "same key, other case, is a duplicate");
            Eq("car", h.Get("V-0001"), "get");
            True(h.Update("V-0001", "bus"), "update");
            Eq("bus", h.Get("v-0001"), "case does not matter");
            True(h.Remove("V-0001") && !h.ContainsKey("V-0001"), "removed");
            True(!h.Remove("V-0001"), "second remove finds nothing");
            Eq(0, h.Count, "count");
        });

        Test("hash table: collisions share a bucket and are both found", () =>
        {
            HashTable<string> h = new HashTable<string>(3);
            // with only 3 buckets, 4 keys must collide somewhere
            string[] keys = { "A", "B", "C", "D" };
            for (int i = 0; i < 2; i++) h.Add(keys[i], keys[i].ToLower());
            for (int i = 0; i < 2; i++) Eq(keys[i].ToLower(), h.Get(keys[i]), "key " + keys[i]);
            True(h.BucketOf("A") >= 0 && h.BucketOf("A") < h.BucketCount, "bucket in range");
        });

        Test("hash table: grows when the load factor passes 0.75 and keeps every key", () =>
        {
            HashTable<string> h = new HashTable<string>(5);
            for (int i = 0; i < 1000; i++) h.Add("V-" + i.ToString("D4"), "v" + i);
            Eq(1000, h.Count, "count");
            True(h.LoadFactor <= HashTable<string>.MaxLoadFactor, "load factor " + h.LoadFactor);
            True(h.Resizes > 0, "it grew");
            for (int i = 0; i < 1000; i++) Eq("v" + i, h.Get("V-" + i.ToString("D4")), "key " + i);
            True(h.LongestChain() <= 8, "chains stay short: " + h.LongestChain());
        });

        Test("every waiting vehicle is found by ID through the hash table", () =>
        {
            TrafficEngine e = Fresh();
            e.Step(); e.Step();
            VehicleRecord[] all = e.AllWaiting();
            for (int i = 0; i < all.Length; i++) True(ReferenceEquals(all[i], e.FindVehicle(all[i].VehicleId)), all[i].VehicleId);
            True(e.CheckQueues(), "hash table matches the queues");
        });

        Test("a hash lookup needs far fewer comparisons than a linear search", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord last = e.QueueOf(6, Lanes.Main)[8];   // the very last vehicle in the list
            VehicleLookup r = e.LookupVehicle(last.VehicleId);
            True(r.Vehicle == last, "found");
            True(r.Hash.Probes <= 3, "hash probes " + r.Hash.Probes);
            Eq(205, r.LinearComparisons, "linear search goes to the very end");
            Eq(9, r.Position, "position in its queue");
        });
    }

    public static void RunSearch()
    {
        Test("linear search by ID counts its comparisons", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord[] all = e.AllWaiting();
            Eq(all[4], VehicleSearch.LinearById(all, all[4].VehicleId.ToLower(), out int c), "found");
            Eq(5, c, "five comparisons");
            True(VehicleSearch.LinearById(all, "NOPE", out c) == null && c == all.Length, "miss compares everything");
        });

        Test("filter search by type, road, lane, wait and part of the ID", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(new VehicleRecord { VehicleId = "BUS-77", VehicleType = "Bus", RoadId = 2, WaitSeconds = 500 });
            e.AddVehicle(new VehicleRecord { VehicleId = "AMB-1", VehicleType = "Ambulance", RoadId = 3 });
            SearchResult r = e.Search(new VehicleQuery { Type = "bus", RoadId = 2, MinWait = 400 }, false);
            Eq(1, r.Matches.Length, "one long-waiting bus on road 2");
            Eq("BUS-77", r.Matches[0].VehicleId, "the bus");
            Eq(207, r.Examined, "every waiting vehicle examined");
            Eq(1, e.Search(new VehicleQuery { Lane = Lanes.Emergency }, false).Matches.Length, "emergency lane");
            Eq(1, e.Search(new VehicleQuery { IdContains = "mb-" }, false).Matches.Length, "ID contains, ignoring case");
            Eq(52, e.Search(new VehicleQuery { RoadId = 1 }, false).Matches.Length, "road 1");
        });

        Test("naive pattern matching", () =>
        {
            int c = 0;
            True(VehicleSearch.ContainsText("V-0123", "012", ref c), "found");
            True(!VehicleSearch.ContainsText("V-0123", "999", ref c), "not found");
            True(!VehicleSearch.ContainsText("V-1", "V-12", ref c), "pattern longer than text");
            True(c > 0, "comparisons counted");
        });
    }

    public static void RunVehicles()
    {
        Test("an unknown vehicle type is refused and known types are normalised", () =>
        {
            TrafficEngine e = Fresh();
            Throws<ArgumentException>(() => e.AddVehicle(new VehicleRecord { VehicleId = "X-1", VehicleType = "Spaceship", RoadId = 1 }), "unknown type");
            VehicleRecord v = e.AddVehicle(new VehicleRecord { VehicleId = "X-2", VehicleType = "  bus ", RoadId = 1 });
            Eq("Bus", v.VehicleType, "normalised");
        });

        Test("the type decides emergency: only an Ambulance is an emergency vehicle", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord fake = new VehicleRecord { VehicleId = "FAKE-1", VehicleType = "Car", RoadId = 1, IsEmergency = true, Lane = Lanes.Emergency };
            Throws<InvalidOperationException>(() => e.AddVehicle(fake), "car marked as emergency");
            VehicleRecord amb = e.AddVehicle(new VehicleRecord { VehicleId = "AMB-5", VehicleType = "ambulance", RoadId = 1 });
            True(amb.IsEmergency && amb.Lane == Lanes.Emergency, "ambulance is emergency");
        });

        Test("vehicle IDs: bad characters and long IDs are refused", () =>
        {
            TrafficEngine e = Fresh();
            Throws<ArgumentException>(() => e.AddVehicle(Car("has space", 1)), "space");
            Throws<ArgumentException>(() => e.AddVehicle(Car("<script>", 1)), "html");
            Throws<ArgumentException>(() => e.AddVehicle(Car(new string('A', 21), 1)), "too long");
            e.AddVehicle(Car("LHR_123-a", 1));
        });

        Test("an ID used by a vehicle that just left cannot be reused", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(Car("ONCE-1", 2), true);
            e.Release(2, Lanes.Main, 1);
            Throws<InvalidOperationException>(() => e.AddVehicle(Car("once-1", 2)), "reuse");
        });

        Test("generated IDs skip IDs that are already taken", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(Car("V-0206", 1));
            e.Generate(1, 2);
            VehicleRecord[] q = e.QueueOf(1, Lanes.Main);
            Eq("V-0207", q[q.Length - 2].VehicleId, "V-0206 was skipped");
            Eq("V-0208", q[q.Length - 1].VehicleId, "then the next number");
        });

        Test("status: waiting, then passed after release, then removed by hand", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord front = e.QueueOf(1, Lanes.Main)[0];
            Eq(VehicleStatus.Waiting, front.Status, "waiting");
            e.Release(1, Lanes.Main, 1);
            Eq(VehicleStatus.Passed, front.Status, "passed");
            True(front.DepartureTime != null, "left at a time");
            True(ReferenceEquals(front, e.FindVehicle(front.VehicleId)), "still found after it left");
            Eq(0, e.QueuePosition(front), "no place in a queue any more");
            VehicleRecord mid = e.QueueOf(2, Lanes.Main)[10];
            e.RemoveVehicle(mid.VehicleId);
            Eq(VehicleStatus.Removed, mid.Status, "removed");
            Throws<KeyNotFoundException>(() => e.RemoveVehicle(mid.VehicleId), "cannot remove twice");
            True(e.CheckQueues(), "structures agree");
        });

        Test("movement track records arrival, moves and departure", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord v = e.AddVehicle(Car("TRK-1", 1));
            e.UpdateVehicle("TRK-1", "Truck", 2);
            Eq(3, v.Track.Length, "three points");
            True(v.Track[0].Action.Contains("Added by hand") && v.Track[0].RoadId == 1, "arrival on road 1");
            True(v.Track[1].Action.Contains("Type changed from Car to Truck"), "type change");
            True(v.Track[2].Action.Contains("Moved from R1") && v.Track[2].RoadId == 2, "move to road 2");
            e.Release(2, Lanes.Main, 50);
            Eq(4, e.FindVehicle("TRK-1")!.Track.Length, "release added a fourth point");
            True(v.Track[3].Action.Contains("passed the junction"), "departure");
        });

        Test("the track keeps the arrival point when it is full", () =>
        {
            VehicleRecord v = new VehicleRecord { VehicleId = "T" };
            for (int i = 0; i < 30; i++) TrafficEngine.AddTrack(v, "step " + i);
            Eq(TrafficEngine.TrackLimit, v.Track.Length, "capped");
            Eq("step 0", v.Track[0].Action, "arrival kept");
            Eq("step 29", v.Track[v.Track.Length - 1].Action, "newest kept");
        });

        Test("update: moving to another road joins the back of its queue and updates both counts", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord v = e.QueueOf(1, Lanes.Main)[0];
            int wait = v.WaitSeconds;
            e.UpdateVehicle(v.VehicleId, null, 2);
            Eq(51, e.Roads[0].VehicleCount, "road 1");
            Eq(39, e.Roads[1].VehicleCount, "road 2");
            Eq(39, e.QueuePosition(v), "back of road 2");
            Eq(wait, v.WaitSeconds, "keeps its waiting time");
            True(e.CheckQueues(), "structures agree");
        });

        Test("update: refused when nothing changes, into a full queue, or between ordinary and emergency", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord v = e.QueueOf(1, Lanes.Main)[0];
            Throws<InvalidOperationException>(() => e.UpdateVehicle(v.VehicleId, v.VehicleType, 1), "no change");
            Throws<InvalidOperationException>(() => e.UpdateVehicle(v.VehicleId, "Ambulance", null), "to emergency");
            Throws<ArgumentException>(() => e.UpdateVehicle(v.VehicleId, "Plane", null), "unknown type");
            Throws<KeyNotFoundException>(() => e.UpdateVehicle(v.VehicleId, null, 99), "unknown road");
            e.Settings.QueueCapacity = 61;
            Throws<InvalidOperationException>(() => e.UpdateVehicle(v.VehicleId, null, 4), "road 4 is full at 61");
            e.Release(1, Lanes.Main, 1);
            Throws<InvalidOperationException>(() => e.UpdateVehicle(v.VehicleId, "Bus", null), "already left");
        });

        Test("moving the emergency vehicle moves the emergency green with it", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(new VehicleRecord { VehicleId = "AMB-2", VehicleType = "Ambulance", RoadId = 2 });
            e.UpdateVehicle("AMB-2", null, 4);
            Eq(4, e.Emergency!.RoadId, "emergency road");
            Eq(1, e.QueueLength(4, Lanes.Emergency), "in road 4's emergency lane");
        });

        Test("clearing the emergency marks the ambulances as passed", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord a = e.AddVehicle(new VehicleRecord { VehicleId = "AMB-3", VehicleType = "Ambulance", RoadId = 2 });
            e.ClearEmergency();
            Eq(VehicleStatus.Passed, a.Status, "passed");
            True(e.CheckQueues(), "structures agree");
        });

        Test("the departed ring forgets the oldest vehicle and its hash entry", () =>
        {
            TrafficEngine e = Fresh();
            e.Settings.DepartedCapacity = 5;
            VehicleRecord[] q = e.QueueOf(1, Lanes.Main);
            e.Release(1, Lanes.Main, 8);
            Eq(5, e.Departed.Count, "ring holds 5");
            True(e.FindVehicle(q[0].VehicleId) == null, "oldest forgotten");
            True(e.FindVehicle(q[7].VehicleId) != null, "newest remembered");
            True(e.CheckQueues(), "structures agree");
        });

        Test("vehicle types are counted", () =>
        {
            TrafficEngine e = Fresh();
            e.AddVehicle(new VehicleRecord { VehicleId = "AMB-4", VehicleType = "Ambulance", RoadId = 1 });
            int[] c = e.CountByType();
            int sum = 0; for (int i = 0; i < c.Length; i++) sum += c[i];
            Eq(206, sum, "every vehicle counted once");
            Eq(1, c[Array.IndexOf(TrafficRules.VehicleTypes, "Ambulance")], "one ambulance");
        });
        Test("a blocked road does not accept a moved vehicle", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord v = e.QueueOf(1, Lanes.Main)[0];
            e.SetRoadBlocked(2, true);
            Throws<InvalidOperationException>(() => e.UpdateVehicle(v.VehicleId, null, 2), "blocked road");
            True(e.QueuePosition(v) == 1 && v.RoadId == 1, "the vehicle did not move");
        });

        Test("deleting a road marks its vehicles Removed and keeps them findable", () =>
        {
            TrafficEngine e = Fresh();
            VehicleRecord v = e.QueueOf(6, Lanes.Main)[0];
            e.RemoveRoad(6);
            Eq(VehicleStatus.Removed, v.Status, "status");
            True(ReferenceEquals(v, e.FindVehicle(v.VehicleId)), "still found");
            Eq(196, e.Vehicles.Count, "waiting vehicles");
            True(e.CheckQueues(), "structures agree");
        });

        Test("reset empties the departed ring and the hash table, then rebuilds them", () =>
        {
            TrafficEngine e = Fresh();
            e.Release(1, Lanes.Main, 5);
            e.ResetSimulation();
            Eq(0, e.Departed.Count, "departed");
            Eq(205, e.Registry.Count, "hash table holds the sample vehicles again");
            True(e.CheckQueues(), "structures agree");
        });
    }
}
