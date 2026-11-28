using VehicleQueue.Models;
using VehicleQueue.Services;

namespace VehicleQueue.Web;

/// <summary>Traffic Density Monitoring endpoints.</summary>
public static class DensityApi
{
    public static void Map(WebApplication app)
    {
        AppState s = app.Services.GetRequiredService<AppState>();
        RouteGroupBuilder api = app.MapGroup("/api/density");

        // counts, density, queue length, waiting time and congestion level of every road
        api.MapGet("", () => s.Do(e => Dto.DensityReport(e)));

        // the saved snapshots, oldest first (for the charts)
        api.MapGet("/history", (int? n) => s.Do(e =>
        {
            int count = n ?? 30;
            if (count < 1 || count > 500) throw new ArgumentException("Show between 1 and 500 snapshots.");
            return Dto.DensityHistory(e, count);
        }));

        api.MapPost("/snapshot", () => s.Do(e =>
        {
            e.RecordDensity();
            return new { message = "Snapshot saved." };
        }));

        api.MapDelete("/history", () => s.Do(e =>
        {
            if (e.DensityLog.IsEmpty) throw new InvalidOperationException("The density history is already empty.");
            int n = e.DensityLog.Count;
            e.ClearDensityLog();
            e.RecordDensity();
            return new { message = $"Cleared {n} snapshots. A fresh one was taken." };
        }));

        api.MapPost("/history/capacity", (DensitySettingsReq r) => s.Do(e =>
        {
            if (r.Capacity < 1 || r.Capacity > 500) throw new ArgumentException("Density history must hold between 1 and 500 snapshots.");
            e.Settings.DensityHistoryCapacity = r.Capacity;
            while (e.DensityLog.Count > r.Capacity) e.DensityLog.DeleteFirst();
            e.Dirty = true;
            return new { message = $"The density history keeps the latest {r.Capacity} snapshots." };
        }));

        // threshold (what 100% means) and road length
        api.MapPost("/roads/{roadId:int}", (int roadId, RoadLimitsReq r) => s.Do(e =>
        {
            e.SetRoadLimits(roadId, r.Threshold, r.LengthMeters);
            return new { message = "Road settings saved. Congestion levels are recalculated." };
        }));
    }
}
