using VehicleQueue.Models;
using VehicleQueue.Services;

namespace VehicleQueue.Web;

public static partial class Dto
{
    public static object Road(Road r, int emergencyQueue = 0, int maxWait = 0, int yellow = TrafficEngine.DefaultYellow) => new
    {
        id = r.Id, name = r.Name, vehicles = r.VehicleCount, threshold = r.Threshold, loadPercent = r.LoadPercent,
        level = TrafficRules.Label(r.Level), wait = r.WaitSeconds, currentGreen = r.CurrentGreen, yellow, lengthMeters = r.LengthMeters, blocked = r.IsBlocked,
        emergencyQueue, maxWait, updated = r.LastUpdate.ToString("yyyy-MM-dd HH:mm:ss"),
    };

    public static object Vehicle(VehicleRecord v, int position = 0) => new
    {
        vehicleId = v.VehicleId, type = v.VehicleType, roadId = v.RoadId, lane = v.Lane, wait = v.WaitSeconds,
        emergency = v.IsEmergency, generated = v.Generated, position, arrival = v.ArrivalTime.ToString("yyyy-MM-dd HH:mm:ss"),
        status = v.Status.ToString(), departed = v.DepartureTime?.ToString("yyyy-MM-dd HH:mm:ss"),
    };

    /// <summary>A vehicle with its whole movement track, for the search page.</summary>
    public static object VehicleDetail(TrafficEngine e, VehicleRecord v, int position, int queueLength)
    {
        TrackPoint[] t = v.Track ?? Array.Empty<TrackPoint>();
        object[] track = new object[t.Length];
        for (int i = 0; i < t.Length; i++)
            track[i] = new { time = t[i].Time.ToString("yyyy-MM-dd HH:mm:ss"), roadId = t[i].RoadId, road = e.FindRoad(t[i].RoadId)?.Name ?? "?", lane = t[i].Lane, action = t[i].Action };
        return new
        {
            vehicleId = v.VehicleId, type = v.VehicleType, roadId = v.RoadId, road = e.FindRoad(v.RoadId)?.Name ?? "?", lane = v.Lane,
            wait = v.WaitSeconds, emergency = v.IsEmergency, generated = v.Generated, status = v.Status.ToString(),
            arrival = v.ArrivalTime.ToString("yyyy-MM-dd HH:mm:ss"), departed = v.DepartureTime?.ToString("yyyy-MM-dd HH:mm:ss"),
            position, queueLength, ahead = position > 0 ? position - 1 : 0, track,
        };
    }

    public static object HashStats(TrafficEngine e) => new
    {
        entries = e.Registry.Count, buckets = e.Registry.BucketCount, loadFactor = Math.Round(e.Registry.LoadFactor, 3),
        maxLoadFactor = VehicleQueue.Hashing.HashTable<VehicleRecord>.MaxLoadFactor, usedBuckets = e.Registry.UsedBuckets(),
        longestChain = e.Registry.LongestChain(), resizes = e.Registry.Resizes, waiting = e.TotalQueued(), departed = e.Departed.Count,
    };

    public static object Event(TrafficEvent e, int position) => new
    {
        position, time = e.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"), roadId = e.RoadId, kind = e.Kind, message = e.Message,
    };

    /// <summary>Roads with the numbers the junction picture needs, plus the emergency-lane count and the longest wait of each road.</summary>
    public static object[] Roads(TrafficEngine e)
    {
        VehicleRecord[] all = e.Vehicles.ToArray();
        object[] list = new object[e.Roads.Count];
        for (int i = 0; i < list.Length; i++)
        {
            Road r = e.Roads[i];
            int emergency = 0, maxWait = 0;
            for (int k = 0; k < all.Length; k++)
            {
                if (all[k].RoadId != r.Id) continue;
                if (all[k].Lane == Lanes.Emergency) emergency++;
                else if (all[k].WaitSeconds > maxWait) maxWait = all[k].WaitSeconds;
            }
            list[i] = Road(r, emergency, maxWait, e.FindSignal(r.Id)?.YellowSeconds ?? TrafficEngine.DefaultYellow);
        }
        return list;
    }

    public static object Settings(AppSettings s) => new
    {
        seed = s.Seed, maxArrivals = s.MaxArrivals, maxDepartures = s.MaxDepartures, stepSeconds = s.StepSeconds,
        queueCapacity = s.QueueCapacity, historyCapacity = s.HistoryCapacity, defaultGreen = s.DefaultGreen, densityHistoryCapacity = s.DensityHistoryCapacity, departedCapacity = s.DepartedCapacity,
    };

    public static object[] Events(TrafficEngine e, int roadFilter, int howMany)
    {
        TrafficEvent[] all = e.History.ToArray();
        object[] buffer = new object[howMany < all.Length ? howMany : all.Length];
        int shown = 0;
        for (int i = all.Length - 1; i >= 0 && shown < buffer.Length; i--)
        {
            if (roadFilter != 0 && all[i].RoadId != roadFilter) continue;
            buffer[shown++] = Event(all[i], i + 1);
        }
        object[] result = new object[shown];
        for (int i = 0; i < shown; i++) result[i] = buffer[i];
        return result;
    }

    /// <summary>The queues of every road: main lane and emergency lane, front first. 'limit' caps how many vehicles are listed per lane.</summary>
    public static object[] Queues(TrafficEngine e, int limit)
    {
        object[] rows = new object[e.Roads.Count];
        for (int i = 0; i < rows.Length; i++)
        {
            Road r = e.Roads[i];
            VehicleRecord[] main = e.QueueOf(r.Id, Lanes.Main);
            VehicleRecord[] emg = e.QueueOf(r.Id, Lanes.Emergency);
            object[] mainList = new object[main.Length < limit ? main.Length : limit];
            for (int k = 0; k < mainList.Length; k++) mainList[k] = Vehicle(main[k], k + 1);
            object[] emgList = new object[emg.Length < limit ? emg.Length : limit];
            for (int k = 0; k < emgList.Length; k++) emgList[k] = Vehicle(emg[k], k + 1);
            rows[i] = new { roadId = r.Id, name = r.Name, mainCount = main.Length, emergencyCount = emg.Length, main = mainList, emergency = emgList };
        }
        return rows;
    }

    public static object State(AppState s, TrafficEngine e)
    {
        int n = e.Roads.Count;
        int arrivedGenerated = 0, manual = 0;
        VehicleRecord[] all = e.Vehicles.ToArray();
        for (int i = 0; i < all.Length; i++) { if (all[i].Generated) arrivedGenerated++; else manual++; }
        int[] byType = e.CountByType();
        object[] types = new object[byType.Length];
        for (int i = 0; i < byType.Length; i++) types[i] = new { type = TrafficRules.VehicleTypes[i], count = byType[i], emergency = TrafficRules.IsEmergencyType(TrafficRules.VehicleTypes[i]) };
        double avgWait = 0;
        for (int i = 0; i < n; i++) avgWait += e.Roads[i].WaitSeconds;
        if (n > 0) avgWait /= n;
        return new
        {
            roads = Roads(e),
            count = n,
            totals = new
            {
                queued = e.TotalQueued(), generated = arrivedGenerated, manual,
                low = e.CountLevel(CongestionLevel.Low), medium = e.CountLevel(CongestionLevel.Medium), high = e.CountLevel(CongestionLevel.High),
                avgWait,
            },
            settings = Settings(e.Settings),
            emergency = e.Emergency == null ? null : new { roadId = e.Emergency.RoadId, road = e.FindRoad(e.Emergency.RoadId)?.Name ?? "?", vehicleId = e.Emergency.VehicleId, since = e.Emergency.Since.ToString("HH:mm:ss") },
            control = Control(e),
            vehicleCount = e.Vehicles.Count,
            types,
            departedCount = e.Departed.Count,
            hash = HashStats(e),
            historyCount = e.History.Count,
            recent = Events(e, 0, 6),
            step = e.StepNumber,
            dataDir = s.Store.DataDir,
        };
    }
}
