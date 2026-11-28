using VehicleQueue.Arrays;
using VehicleQueue.LinkedLists;
using VehicleQueue.Models;

namespace VehicleQueue.Services;

/// <summary>Everything the density page shows for one road, worked out from the real queue.</summary>
public sealed class RoadDensity
{
    public Road Road = null!;
    public int MainCount;
    public int EmergencyCount;
    public int Cars, Bikes, Buses, Trucks;
    public int WaitSum, MaxWait, LongWaiters;
    public double QueueLengthM;
    public double DensityPerKm;
    public int Occupancy;
    public int AvgWait => MainCount == 0 ? 0 : WaitSum / MainCount;
    public double QueueFillPercent => Road.LengthMeters > 0 ? QueueLengthM * 100.0 / Road.LengthMeters : 0;
}

/// <summary>
/// Module: Traffic Density Monitoring.
///   Counts, density, queue length and waiting time are calculated from the real vehicle list, in one pass.
///   Congestion level uses the rule that was already in the project (TrafficRules.Classify: below 40% of the threshold is LOW,
///   40% up to 80% is MEDIUM, 80% or more is HIGH).
///   DensityLog : CircularDoublyLinkedList used as a ring of snapshots. Newest at the tail, oldest dropped from the head when full.
/// </summary>
public sealed partial class TrafficEngine
{
    public CircularDoublyLinkedList<DensitySnapshot> DensityLog = new CircularDoublyLinkedList<DensitySnapshot>();

    public static readonly int[] SampleLengths = { 700, 800, 400, 600, 500, 900 };
    public const int DefaultLength = 500;

    /// <summary>Roads from an older data file have no length. Give them the sample length (or a default) so density can be worked out.</summary>
    public void EnsureRoadLengths()
    {
        for (int i = 0; i < Roads.Count; i++)
        {
            if (Roads[i].LengthMeters >= TrafficRules.MinLength) continue;
            int id = Roads[i].Id;
            Roads[i].LengthMeters = id >= 1 && id <= SampleLengths.Length ? SampleLengths[id - 1] : DefaultLength;
            Dirty = true;
        }
    }

    // ---------- the numbers ----------
    /// <summary>One entry per road, in road order.</summary>
    public RoadDensity[] ComputeDensity()
    {
        int n = Roads.Count;
        RoadDensity[] rows = new RoadDensity[n];
        for (int i = 0; i < n; i++) rows[i] = new RoadDensity { Road = Roads[i] };
        VehicleRecord[] all = Vehicles.ToArray();
        for (int k = 0; k < all.Length; k++)
        {
            VehicleRecord v = all[k];
            int i = FindRoadIndex(v.RoadId);
            if (i < 0) continue;
            RoadDensity d = rows[i];
            if (v.Lane == Lanes.Emergency) { d.EmergencyCount++; continue; }
            d.MainCount++;
            d.WaitSum += v.WaitSeconds;
            if (v.WaitSeconds > d.MaxWait) d.MaxWait = v.WaitSeconds;
            if (v.WaitSeconds > TrafficRules.LongWaitSeconds) d.LongWaiters++;
            d.QueueLengthM += TrafficRules.VehicleLength(v.VehicleType) + TrafficRules.QueueGapMeters;
            switch ((v.VehicleType ?? "").Trim().ToLowerInvariant())
            {
                case "bike": d.Bikes++; break;
                case "bus": d.Buses++; break;
                case "truck": d.Trucks++; break;
                default: d.Cars++; break;
            }
        }
        for (int i = 0; i < n; i++)
        {
            RoadDensity d = rows[i];
            if (d.QueueLengthM > 0) d.QueueLengthM -= TrafficRules.QueueGapMeters;       // no gap after the last vehicle
            d.QueueLengthM = Math.Round(d.QueueLengthM, 1);
            d.DensityPerKm = d.Road.LengthMeters > 0 ? Math.Round(d.MainCount * 1000.0 / d.Road.LengthMeters, 1) : 0;
            d.Occupancy = d.Road.Threshold > 0 ? (int)((long)d.MainCount * 100 / d.Road.Threshold) : 0;
        }
        return rows;
    }

    /// <summary>Roads ordered from the most to the least crowded (by percent of threshold, then by longest wait). Insertion sort, written by hand like the rest of the project.</summary>
    public RoadDensity[] RankByDensity(RoadDensity[] rows)
    {
        RoadDensity[] a = (RoadDensity[])rows.Clone();
        for (int i = 1; i < a.Length; i++)
        {
            RoadDensity key = a[i];
            int j = i - 1;
            while (j >= 0 && Worse(key, a[j])) { a[j + 1] = a[j]; j--; }
            a[j + 1] = key;
        }
        return a;
    }

    private static bool Worse(RoadDensity x, RoadDensity y)
    {
        if (x.Occupancy != y.Occupancy) return x.Occupancy > y.Occupancy;
        return x.MaxWait > y.MaxWait;
    }

    /// <summary>The roads classified HIGH, most crowded first.</summary>
    public RoadDensity[] CongestedRoads(RoadDensity[] rows)
    {
        RoadDensity[] ranked = RankByDensity(rows);
        int n = 0;
        for (int i = 0; i < ranked.Length; i++) if (ranked[i].Road.Level == CongestionLevel.High) n++;
        RoadDensity[] result = new RoadDensity[n];
        int at = 0;
        for (int i = 0; i < ranked.Length; i++) if (ranked[i].Road.Level == CongestionLevel.High) result[at++] = ranked[i];
        return result;
    }

    // ---------- road settings ----------
    /// <summary>Change a road's threshold (the vehicle count that means 100%) and length. The congestion levels are recalculated.</summary>
    public void SetRoadLimits(int roadId, int threshold, int lengthMeters)
    {
        Road road = FindRoad(roadId) ?? throw new KeyNotFoundException($"No road with ID {roadId}.");
        if (threshold < TrafficRules.MinThreshold || threshold > TrafficRules.MaxThreshold) throw new ArgumentException($"Threshold must be between {TrafficRules.MinThreshold} and {TrafficRules.MaxThreshold} vehicles.");
        if (lengthMeters < TrafficRules.MinLength || lengthMeters > TrafficRules.MaxLength) throw new ArgumentException($"Road length must be between {TrafficRules.MinLength} and {TrafficRules.MaxLength} metres.");
        road.Threshold = threshold;
        road.LengthMeters = lengthMeters;
        Log(roadId, "Density", $"{road.Name}: threshold {threshold} vehicles, length {lengthMeters} m");
        SyncRoads();
    }

    // ---------- snapshots ----------
    public DensitySnapshot RecordDensity()
    {
        RoadDensity[] rows = ComputeDensity();
        DensitySample[] samples = new DensitySample[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            RoadDensity d = rows[i];
            samples[i] = new DensitySample
            {
                RoadId = d.Road.Id, Vehicles = d.MainCount, AvgWait = d.AvgWait, MaxWait = d.MaxWait,
                QueueLengthM = (int)Math.Round(d.QueueLengthM), DensityPerKm = d.DensityPerKm, Occupancy = d.Occupancy, Level = d.Road.Level,
            };
        }
        DensitySnapshot snap = new DensitySnapshot { Time = DateTime.Now, Step = StepNumber, Roads = samples };
        DensityLog.InsertLast(snap);
        while (DensityLog.Count > Settings.DensityHistoryCapacity) DensityLog.DeleteFirst();
        Dirty = true;
        return snap;
    }

    public void ClearDensityLog()
    {
        DensityLog.Clear();
        Dirty = true;
    }
}
