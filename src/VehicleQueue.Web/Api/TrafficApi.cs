using VehicleQueue.Models;
using VehicleQueue.Searching;
using VehicleQueue.Services;

namespace VehicleQueue.Web;

public static class TrafficApi
{
    public static void Map(WebApplication app)
    {
        AppState s = app.Services.GetRequiredService<AppState>();
        RouteGroupBuilder api = app.MapGroup("/api");

        api.MapGet("/state", () => s.Do(e => Dto.State(s, e)));

        // ---------- vehicles and queues ----------
        api.MapGet("/queues", (int? limit) => s.Do(e =>
        {
            int cap = limit ?? 30;
            if (cap < 1 || cap > 500) throw new ArgumentException("Limit must be between 1 and 500.");
            return new { capacity = e.Settings.QueueCapacity, queues = Dto.Queues(e, cap) };
        }));

        // List and search vehicles: sequential (linear) search with filters. 'status' is Waiting (default), Passed, Removed, Departed or All.
        api.MapGet("/vehicles", (int? road, string? lane, string? type, string? q, string? status, int? minWait) => s.Do(e =>
        {
            VehicleQuery query = new VehicleQuery { RoadId = road ?? 0, Lane = string.IsNullOrEmpty(lane) ? null : lane, IdContains = q, MinWait = minWait ?? 0 };
            if (!string.IsNullOrWhiteSpace(type))
                query.Type = TrafficRules.NormalizeType(type) ?? throw new ArgumentException($"Unknown vehicle type '{type}'.");
            string st = string.IsNullOrWhiteSpace(status) ? "Waiting" : status.Trim();
            bool departedToo = true;
            if (st.Equals("Waiting", StringComparison.OrdinalIgnoreCase)) { query.Status = VehicleStatus.Waiting; departedToo = false; }
            else if (st.Equals("Passed", StringComparison.OrdinalIgnoreCase)) query.Status = VehicleStatus.Passed;
            else if (st.Equals("Removed", StringComparison.OrdinalIgnoreCase)) query.Status = VehicleStatus.Removed;
            else if (!st.Equals("All", StringComparison.OrdinalIgnoreCase) && !st.Equals("Departed", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Status must be Waiting, Passed, Removed, Departed or All.");
            bool onlyDeparted = st.Equals("Departed", StringComparison.OrdinalIgnoreCase);

            VehicleRecord[] all = departedToo ? e.AllKnown() : e.AllWaiting();
            // queue position of each waiting vehicle inside its own road and lane (1 = front). AllKnown lists the waiting vehicles first.
            int[] positions = new int[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Status != VehicleStatus.Waiting) continue;
                int pos = 1;
                for (int j = 0; j < i; j++) if (all[j].Status == VehicleStatus.Waiting && all[j].RoadId == all[i].RoadId && all[j].Lane == all[i].Lane) pos++;
                positions[i] = pos;
            }
            int comparisons = 0, shown = 0;
            object[] buffer = new object[all.Length];
            for (int i = 0; i < all.Length; i++)
            {
                if (onlyDeparted && all[i].Status == VehicleStatus.Waiting) continue;
                if (!VehicleSearch.Matches(all[i], query, ref comparisons)) continue;
                buffer[shown++] = Dto.Vehicle(all[i], positions[i]);
            }
            object[] rows = new object[shown];
            for (int i = 0; i < shown; i++) rows[i] = buffer[i];
            return new { type = e.Vehicles.TypeName, total = all.Length, count = shown, examined = all.Length, comparisons, valid = e.CheckQueues(), vehicles = rows };
        }));

        // Find one vehicle by ID with the hash table. Also reports what a linear search would have cost.
        api.MapGet("/vehicles/{id}", (string id) => s.Do(e =>
        {
            VehicleLookup r = e.LookupVehicle(id);
            return new
            {
                found = r.Vehicle != null, key = r.Hash.Key, bucket = r.Hash.Bucket, probes = r.Hash.Probes, chainLength = r.Hash.ChainLength,
                buckets = e.Registry.BucketCount, hashCode = VehicleQueue.Hashing.HashTable<VehicleRecord>.HashCode(r.Hash.Key),
                linearComparisons = r.LinearComparisons, searched = r.SearchedRecords,
                vehicle = r.Vehicle == null ? null : Dto.VehicleDetail(e, r.Vehicle, r.Position, r.QueueLength),
            };
        }));

        // Change a waiting vehicle's type and/or road.
        api.MapPut("/vehicles/{id}", (string id, UpdateVehicleReq r) => s.Do(e =>
        {
            VehicleRecord v = e.UpdateVehicle(id, r.Type, r.RoadId);
            Road road = e.FindRoad(v.RoadId)!;
            return new { message = $"{v.VehicleId} updated: {v.VehicleType} on {road.Name}, number {e.QueuePosition(v)} in line.", vehicle = Dto.Vehicle(v, e.QueuePosition(v)) };
        }));

        // Vehicles that already left (newest first), from the Departed ring.
        api.MapGet("/departed", (int? n) => s.Do(e =>
        {
            int count = n ?? 30;
            if (count < 1 || count > 500) throw new ArgumentException("Show between 1 and 500 vehicles.");
            VehicleRecord[] gone = e.Departed.ToArray();
            int shown = Math.Min(count, gone.Length);
            object[] rows = new object[shown];
            for (int i = 0; i < shown; i++) rows[i] = Dto.Vehicle(gone[gone.Length - 1 - i]);
            return new { total = gone.Length, capacity = e.Settings.DepartedCapacity, listType = e.Departed.TypeName, vehicles = rows };
        }));

        // The hash table itself: statistics and the keys in a range of buckets.
        api.MapGet("/hashtable", (int? from, int? count) => s.Do(e =>
        {
            int f = from ?? 0, c = count ?? 40;
            if (f < 0 || c < 1 || c > 200) throw new ArgumentException("From must be 0 or more and count between 1 and 200.");
            string[][] rows = e.Registry.Snapshot(f, c);
            object[] buckets = new object[rows.Length];
            for (int i = 0; i < rows.Length; i++) buckets[i] = new { index = f + i, keys = rows[i] };
            return new { stats = Dto.HashStats(e), from = f, buckets };
        }));

        api.MapPost("/vehicles", (VehicleReq r) => s.Do(e =>
        {
            VehicleRecord v = new VehicleRecord
            {
                VehicleId = r.VehicleId ?? "", VehicleType = r.Type ?? "Car", RoadId = r.RoadId, Lane = r.Lane ?? "",
                WaitSeconds = r.Wait, IsEmergency = r.Emergency,
            };
            VehicleRecord added = e.AddVehicle(v, r.Where == "front");
            Road road = e.FindRoad(added.RoadId)!;
            string msg = $"{added.VehicleId} ({added.VehicleType}) joined {road.Name}, {(added.Lane == Lanes.Main ? "main lane" : "emergency lane")}.";
            if (added.IsEmergency) msg += " Its signal goes green now.";
            return new { message = msg, vehicle = Dto.Vehicle(added) };
        }));

        api.MapDelete("/vehicles/{id}", (string id) => s.Do(e =>
        {
            VehicleRecord v = e.RemoveVehicle(id);
            return new { message = $"{v.VehicleId} removed." };
        }));

        api.MapPost("/queues/{roadId:int}/release", (int roadId, ReleaseReq r) => s.Do(e =>
        {
            string lane = string.IsNullOrEmpty(r.Lane) ? Lanes.Main : r.Lane;
            VehicleRecord[] gone = e.Release(roadId, lane, r.Count < 1 ? 1 : r.Count);
            string ids = gone.Length <= 3 ? string.Join(", ", System.Linq.Enumerable.Select(gone, x => x.VehicleId)) : $"{gone[0].VehicleId} and {gone.Length - 1} more";
            return new { message = $"{gone.Length} vehicle(s) left the front of the queue: {ids}." };
        }));

        api.MapPost("/emergency/clear", () => s.Do(e =>
        {
            if (!e.ClearEmergency()) throw new InvalidOperationException("No emergency is active.");
            return new { message = "Emergency cleared. The normal signal cycle resumes." };
        }));

        // ---------- automatic generation and movement ----------
        api.MapPost("/sim/step", (StepsReq r) => s.Do(e =>
        {
            if (r.Steps < 1 || r.Steps > 50) throw new ArgumentException("Steps must be between 1 and 50.");
            int arrived = 0, left = 0, away = 0;
            for (int i = 0; i < r.Steps; i++)
            {
                StepResult res = e.Step();
                arrived += res.Arrived; left += res.Released; away += res.TurnedAway;
            }
            return new { message = $"Ran {r.Steps} step(s): {arrived} vehicles arrived, {left} left the front of the queues{(away > 0 ? $", {away} turned away (queue full)" : "")}.", arrived, left, away };
        }));

        api.MapPost("/sim/generate", (GenerateReq r) => s.Do(e =>
        {
            if (r.Count < 1 || r.Count > 500) throw new ArgumentException("Generate between 1 and 500 vehicles.");
            int added = 0, asked = 0;
            if (r.RoadId == 0)
            {
                for (int i = 0; i < e.Roads.Count; i++)
                {
                    if (e.Roads[i].IsBlocked) continue;
                    added += e.Generate(e.Roads[i].Id, r.Count); asked += r.Count;
                }
                e.Log(0, "Vehicle", $"Generated {added} vehicle(s) across all roads");
            }
            else
            {
                Road road = e.FindRoad(r.RoadId) ?? throw new KeyNotFoundException($"No road with ID {r.RoadId}.");
                added = e.Generate(r.RoadId, r.Count); asked = r.Count;
                e.Log(r.RoadId, "Vehicle", $"Generated {added} vehicle(s) on {road.Name}");
            }
            e.SyncRoads();
            return new { message = added == asked ? $"Generated {added} vehicle(s)." : $"Generated {added} of {asked}. The rest did not fit (queue capacity {e.Settings.QueueCapacity})." };
        }));

        api.MapPost("/sim/seed", (SeedReq r) => s.Do(e =>
        {
            if (r.Seed < 0) throw new ArgumentException("Seed cannot be negative.");
            e.Settings.Seed = r.Seed;
            e.ReseedRandom();
            e.Log(0, "Simulation", $"Seed set to {r.Seed}");
            return new { message = "Seed set. The same seed from the same starting data gives the same steps." };
        }));

        api.MapPost("/sim/limits", (LimitsReq r) => s.Do(e =>
        {
            int a = r.MaxArrivals ?? e.Settings.MaxArrivals, d = r.MaxDepartures ?? e.Settings.MaxDepartures;
            int sec = r.StepSeconds ?? e.Settings.StepSeconds, cap = r.QueueCapacity ?? e.Settings.QueueCapacity;
            if (a < 0 || d < 0 || a > 1000 || d > 1000) throw new ArgumentException("Arrival and departure limits must be between 0 and 1000.");
            if (sec < 1 || sec > 600) throw new ArgumentException("Seconds per step must be between 1 and 600.");
            if (cap < 1 || cap > 1000) throw new ArgumentException("Queue capacity must be between 1 and 1000.");
            e.Settings.MaxArrivals = a; e.Settings.MaxDepartures = d; e.Settings.StepSeconds = sec; e.Settings.QueueCapacity = cap;
            e.Log(0, "Simulation", $"Arrivals 0..{a}, departures 0..{d}, {sec}s per step, queue capacity {cap}");
            return new { message = "Generation settings saved." };
        }));

        api.MapPost("/sim/reset", () => s.Do(e =>
        {
            e.ResetSimulation();
            return new { message = "Reset to the sample data." };
        }));

        // ---------- history ----------
        api.MapGet("/history", (int? road, int? n) => s.Do(e =>
        {
            int count = n ?? 50;
            if (count < 1 || count > 500) throw new ArgumentException("Show between 1 and 500 events.");
            return new { total = e.History.Count, capacity = e.Settings.HistoryCapacity, events = Dto.Events(e, road ?? 0, count), listType = e.History.TypeName };
        }));
        api.MapDelete("/history/{position:int}", (int position) => s.Do(e =>
        {
            if (position < 1 || position > e.History.Count) throw new ArgumentOutOfRangeException(nameof(position), "No event at that position.");
            e.History.DeleteAt(position - 1);
            e.Dirty = true;
            return new { message = "Event deleted." };
        }));
        api.MapDelete("/history", () => s.Do(e =>
        {
            if (e.History.IsEmpty) throw new InvalidOperationException("History is already empty.");
            int n = e.History.Count;
            e.History.Clear();
            e.Dirty = true;
            return new { message = $"Cleared {n} events." };
        }));
    }
}
