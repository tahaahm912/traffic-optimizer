using VehicleQueue.Models;
using VehicleQueue.Services;

namespace VehicleQueue.Web;

/// <summary>Traffic Signal Management endpoints.</summary>
public static class SignalApi
{
    public static void Map(WebApplication app)
    {
        AppState s = app.Services.GetRequiredService<AppState>();
        RouteGroupBuilder api = app.MapGroup("/api/signals");

        // all signals, the control mode and the timing limits
        api.MapGet("", () => s.Do(e => Dto.Signals(e)));

        // set the fixed timing of one signal
        api.MapPost("/{roadId:int}/timing", (int roadId, TimingReq r) => s.Do(e =>
        {
            e.SetTiming(roadId, r.Green, r.Yellow);
            return new { message = $"Timing saved: green {r.Green}s, yellow {r.Yellow}s.", signals = Dto.Signals(e) };
        }));

        // the same timing for every signal
        api.MapPost("/timing", (TimingReq r) => s.Do(e =>
        {
            e.SetTimingAll(r.Green, r.Yellow);
            return new { message = $"All signals set to green {r.Green}s, yellow {r.Yellow}s.", signals = Dto.Signals(e) };
        }));

        // maintain the information kept about a signal
        api.MapPost("/{roadId:int}/info", (int roadId, SignalInfoReq r) => s.Do(e =>
        {
            e.SetSignalInfo(roadId, r.Location, r.Installed, r.Notes);
            return new { message = "Signal information saved.", signals = Dto.Signals(e) };
        }));

        // set one lamp: Green holds this signal green, Yellow ends its green now, Red stops everything
        api.MapPost("/{roadId:int}/light", (int roadId, LightReq r) => s.Do(e =>
        {
            Road road = e.FindRoad(roadId) ?? throw new KeyNotFoundException($"No road with ID {roadId}.");
            SignalRecord sig = e.FindSignal(roadId) ?? throw new KeyNotFoundException($"No signal for road {roadId}.");
            string color = (r.Color ?? "").Trim();
            if (string.Equals(color, "Green", StringComparison.OrdinalIgnoreCase))
            {
                e.HoldGreen(roadId);
                return new { message = $"{road.Name} is held green. The green signal changes through yellow and all-red first.", control = Dto.Control(e), command = (object?)null };
            }
            if (sig.State == "Off") throw new InvalidOperationException($"{road.Name} is not on the junction right now, so its lamp cannot be set. Put it on an arm on the Live junction page.");
            if (string.Equals(color, "Yellow", StringComparison.OrdinalIgnoreCase))
            {
                if (sig.State != "Green") throw new InvalidOperationException($"Only the green signal can be set to yellow. {road.Name} is {sig.State.ToLowerInvariant()}.");
                if (e.Control.Mode == "Manual") e.ReleaseToAuto();
                e.LogSwitch(roadId, $"Manual: {road.Name} set to yellow, the cycle moves on");
                return new { message = $"{road.Name} goes yellow now, then red. The cycle moves to the next signal.", control = Dto.Control(e), command = (object?)new { type = "next" } };
            }
            if (string.Equals(color, "Red", StringComparison.OrdinalIgnoreCase))
            {
                if (sig.State == "Red") throw new InvalidOperationException($"{road.Name} is already red.");
                e.HoldAllRed();
                return new { message = "All signals are going to red (the green signal passes through yellow first). They stay red until you release them.", control = Dto.Control(e), command = (object?)null };
            }
            throw new ArgumentException("Colour must be Red, Yellow or Green.");
        }));

        // switch commands for the automatic cycle: move on now, or give a chosen road the next green
        api.MapPost("/switch", (SwitchReq r) => s.Do(e =>
        {
            if (e.Control.Mode == "Manual") throw new InvalidOperationException("The signals are under manual control. Return to automatic first, or use the Green button of another signal.");
            string action = (r.Action ?? "").Trim().ToLowerInvariant();
            if (action == "next")
            {
                e.LogSwitch(0, "Switch: green ends now, the cycle moves to the next signal");
                return new { message = "Switching to the next signal. The green signal passes through yellow and all-red first.", control = Dto.Control(e), command = (object)new { type = "next" } };
            }
            if (action == "to")
            {
                Road road = e.FindRoad(r.RoadId) ?? throw new KeyNotFoundException($"No road with ID {r.RoadId}.");
                SignalRecord sig = e.FindSignal(r.RoadId)!;
                if (sig.State == "Off") throw new InvalidOperationException($"{road.Name} is not on the junction right now.");
                if (sig.State == "Green") throw new InvalidOperationException($"{road.Name} is already green.");
                e.LogSwitch(r.RoadId, $"Switch: {road.Name} gets the next green");
                return new { message = $"{road.Name} gets the next green.", control = Dto.Control(e), command = (object)new { type = "to", roadId = r.RoadId } };
            }
            throw new ArgumentException("Action must be 'next' or 'to'.");
        }));

        // all red, or back to the automatic cycle
        api.MapPost("/control", (ControlReq r) => s.Do(e =>
        {
            string action = (r.Action ?? "").Trim().ToLowerInvariant();
            if (action == "all-red")
            {
                if (e.Control.Mode == "Manual" && e.Control.HoldRoadId == 0) throw new InvalidOperationException("All signals are already held red.");
                e.HoldAllRed();
                return new { message = "All signals are going to red and will stay red.", control = Dto.Control(e) };
            }
            if (action == "auto")
            {
                if (!e.ReleaseToAuto()) throw new InvalidOperationException("The signals are already in automatic mode.");
                return new { message = "Automatic mode. The fixed-time cycle resumes.", control = Dto.Control(e) };
            }
            throw new ArgumentException("Action must be 'all-red' or 'auto'.");
        }));

        // the junction reports the lamp colours it is showing (called by the page when a light changes)
        api.MapPost("/report", (ReportReq r) => s.Do(e =>
        {
            int changed = 0;
            if (r.States != null)
                for (int i = 0; i < r.States.Length && i < 50; i++)
                    if (r.States[i] != null && e.ReportState(r.States[i].RoadId, r.States[i].State ?? "")) changed++;
            return new { changed, signals = Dto.Signals(e) };
        }));
    }
}
