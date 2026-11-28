using VehicleQueue.Models;
using VehicleQueue.Services;

namespace VehicleQueue.Web;

/// <summary>Response shapes for the Traffic Signal Management and Traffic Density Monitoring modules.</summary>
public static partial class Dto
{
    public static object Control(TrafficEngine e) => new
    {
        mode = e.Control.Mode, holdRoadId = e.Control.HoldRoadId,
        holdRoad = e.Control.HoldRoadId == 0 ? null : e.FindRoad(e.Control.HoldRoadId)?.Name,
        since = e.Control.Since.ToString("HH:mm:ss"),
    };

    public static object Signal(TrafficEngine e, SignalRecord s)
    {
        Road? r = e.FindRoad(s.RoadId);
        return new
        {
            signalId = "S-" + s.RoadId.ToString("D2"), roadId = s.RoadId, road = r?.Name ?? "?", location = s.Location, installed = s.Installed, notes = s.Notes,
            green = r?.CurrentGreen ?? 0, yellow = s.YellowSeconds, state = s.State, switchCount = s.SwitchCount,
            lastChange = s.LastChange.ToString("yyyy-MM-dd HH:mm:ss"),
        };
    }

    public static object Signals(TrafficEngine e)
    {
        object[] list = new object[e.Signals.Count];
        for (int i = 0; i < list.Length; i++) list[i] = Signal(e, e.Signals[i]);
        return new
        {
            control = Control(e), signals = list,
            limits = new { minGreen = TrafficRules.MinGreen, maxGreen = TrafficRules.MaxGreen, minYellow = TrafficRules.MinYellow, maxYellow = TrafficRules.MaxYellow, allRed = TrafficRules.AllRedSeconds },
            emergency = e.Emergency == null ? null : new { roadId = e.Emergency.RoadId, road = e.FindRoad(e.Emergency.RoadId)?.Name ?? "?", vehicleId = e.Emergency.VehicleId },
        };
    }

    public static object Density(RoadDensity d) => new
    {
        roadId = d.Road.Id, name = d.Road.Name, vehicles = d.MainCount, emergency = d.EmergencyCount,
        types = new { cars = d.Cars, bikes = d.Bikes, buses = d.Buses, trucks = d.Trucks },
        threshold = d.Road.Threshold, lengthMeters = d.Road.LengthMeters, densityPerKm = d.DensityPerKm, occupancy = d.Occupancy,
        level = TrafficRules.Label(d.Road.Level), queueVehicles = d.MainCount, queueLengthM = d.QueueLengthM, queueFillPercent = Math.Round(d.QueueFillPercent, 1),
        avgWait = d.AvgWait, maxWait = d.MaxWait, totalWait = d.WaitSum, longWaiters = d.LongWaiters,
    };

    public static object DensityReport(TrafficEngine e)
    {
        RoadDensity[] rows = e.ComputeDensity();
        RoadDensity[] ranked = e.RankByDensity(rows);
        RoadDensity[] congested = e.CongestedRoads(rows);
        object[] roads = new object[rows.Length];
        for (int i = 0; i < rows.Length; i++) roads[i] = Density(rows[i]);
        object[] rank = new object[ranked.Length];
        for (int i = 0; i < ranked.Length; i++) rank[i] = new { rank = i + 1, roadId = ranked[i].Road.Id };
        object[] hot = new object[congested.Length];
        for (int i = 0; i < congested.Length; i++) hot[i] = Density(congested[i]);

        int vehicles = 0, longWaiters = 0, queueM = 0;
        long waitSum = 0;
        int low = 0, medium = 0, high = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            vehicles += rows[i].MainCount; waitSum += rows[i].WaitSum; longWaiters += rows[i].LongWaiters; queueM += (int)Math.Round(rows[i].QueueLengthM);
            switch (rows[i].Road.Level) { case CongestionLevel.Low: low++; break; case CongestionLevel.Medium: medium++; break; default: high++; break; }
        }
        RoadDensity? longest = null, slowest = null;
        for (int i = 0; i < rows.Length; i++)
        {
            if (longest == null || rows[i].QueueLengthM > longest.QueueLengthM) longest = rows[i];
            if (slowest == null || rows[i].AvgWait > slowest.AvgWait) slowest = rows[i];
        }
        return new
        {
            roads, ranking = rank, congested = hot,
            totals = new
            {
                vehicles, avgWait = vehicles == 0 ? 0 : (int)(waitSum / vehicles), longWaiters, queueLengthM = queueM, low, medium, high,
                longestQueueRoad = longest == null ? null : longest.Road.Name, longestQueueM = longest == null ? 0 : longest.QueueLengthM,
                slowestRoad = slowest == null || slowest.AvgWait == 0 ? null : slowest.Road.Name, slowestWait = slowest == null ? 0 : slowest.AvgWait,
            },
            rules = new { lowBelow = 40, highFrom = 80, longWaitSeconds = TrafficRules.LongWaitSeconds, gapMeters = TrafficRules.QueueGapMeters },
            step = e.StepNumber, snapshots = e.DensityLog.Count, capacity = e.Settings.DensityHistoryCapacity,
        };
    }

    public static object DensityHistory(TrafficEngine e, int howMany)
    {
        DensitySnapshot[] all = e.DensityLog.ToArray();
        int from = all.Length > howMany ? all.Length - howMany : 0;
        object[] list = new object[all.Length - from];
        for (int i = from; i < all.Length; i++)
        {
            DensitySnapshot sn = all[i];
            object[] roads = new object[sn.Roads.Length];
            for (int k = 0; k < roads.Length; k++)
            {
                DensitySample d = sn.Roads[k];
                roads[k] = new { roadId = d.RoadId, vehicles = d.Vehicles, avgWait = d.AvgWait, maxWait = d.MaxWait, queueLengthM = d.QueueLengthM, densityPerKm = d.DensityPerKm, occupancy = d.Occupancy, level = TrafficRules.Label(d.Level) };
            }
            list[i - from] = new { step = sn.Step, time = sn.Time.ToString("HH:mm:ss"), roads };
        }
        return new { total = all.Length, capacity = e.Settings.DensityHistoryCapacity, listType = e.DensityLog.TypeName, snapshots = list };
    }
}
