using VehicleQueue.Models;

namespace VehicleQueue.Services;

public static class TrafficRules
{
    /// <summary>The vehicle types the generator and the add form know about.</summary>
    public static readonly string[] VehicleTypes = { "Car", "Bike", "Bus", "Truck", "Ambulance" };

    /// <summary>
    /// LOW: count below 40% of threshold. MEDIUM: 40% up to (not including) 80%. HIGH: 80% or more.
    /// Integer maths only (count*100 compared with 40*threshold), so the boundaries are exact.
    /// </summary>
    public static CongestionLevel Classify(int vehicleCount, int threshold)
    {
        if (threshold <= 0) throw new ArgumentOutOfRangeException(nameof(threshold), "Threshold must be above zero.");
        long scaled = (long)vehicleCount * 100;
        if (scaled < 40L * threshold) return CongestionLevel.Low;
        if (scaled < 80L * threshold) return CongestionLevel.Medium;
        return CongestionLevel.High;
    }

    public static string Label(CongestionLevel l) => l switch
    {
        CongestionLevel.Low => "LOW",
        CongestionLevel.Medium => "MEDIUM",
        _ => "HIGH",
    };

    // ---------- signal timing limits ----------
    public const int MinGreen = 5, MaxGreen = 120, MinYellow = 1, MaxYellow = 10;
    /// <summary>The shortest all-red gap the junction leaves between two greens (the junction clock may keep it longer until the crossing is empty).</summary>
    public const int AllRedSeconds = 1;
    public static readonly string[] LightStates = { "Red", "Yellow", "Green", "Off" };

    /// <summary>Returns an error text, or null when the timing can be used. Green is the whole go phase; yellow is its last part.</summary>
    public static string? ValidateTiming(int green, int yellow)
    {
        if (green < MinGreen || green > MaxGreen) return $"Green time must be between {MinGreen} and {MaxGreen} seconds.";
        if (yellow < MinYellow || yellow > MaxYellow) return $"Yellow time must be between {MinYellow} and {MaxYellow} seconds.";
        if (yellow * 2 > green) return "Yellow time can be at most half of the green time.";
        return null;
    }

    // ---------- density ----------
    public const int MinLength = 50, MaxLength = 5000, MinThreshold = 1, MaxThreshold = 1000;
    public const int LongWaitSeconds = 60;
    /// <summary>Gap left between two queued vehicles, in metres.</summary>
    public const double QueueGapMeters = 1.5;

    /// <summary>Road space one vehicle takes in a queue (its length), in metres.</summary>
    public static double VehicleLength(string type) => (type ?? "").Trim().ToLowerInvariant() switch
    {
        "bike" => 2.0,
        "car" => 4.5,
        "ambulance" => 6.0,
        "truck" => 9.0,
        "bus" => 12.0,
        _ => 4.5,
    };

    /// <summary>Returns an error text, or null when the settings can be used.</summary>
    public static string? ValidateSettings(AppSettings s)
    {
        if (s.Seed < 0) return "Seed cannot be negative.";
        if (s.MaxArrivals < 0 || s.MaxDepartures < 0) return "Arrivals and departures cannot be negative.";
        if (s.HistoryCapacity < 1) return "History capacity must be at least 1.";
        if (s.DefaultThreshold < 1) return "Default threshold must be at least 1.";
        if (s.DefaultGreen < 1) return "Green time must be at least 1 second.";
        if (s.StepSeconds < 1) return "Seconds per step must be at least 1.";
        if (s.QueueCapacity < 1) return "Queue capacity must be at least 1.";
        if (s.NextVehicleNumber < 1) return "Vehicle counter must be at least 1.";
        if (s.DensityHistoryCapacity < 1 || s.DensityHistoryCapacity > 500) return "Density history must hold between 1 and 500 snapshots.";
        if (s.DepartedCapacity < 1) return "Departed-vehicle memory must be at least 1.";
        return null;
    }

    /// <summary>The known type with this name ("bus" gives "Bus"), or null when the type is not one of VehicleTypes.</summary>
    public static string? NormalizeType(string? type)
    {
        string t = (type ?? "").Trim();
        for (int i = 0; i < VehicleTypes.Length; i++)
            if (string.Equals(VehicleTypes[i], t, StringComparison.OrdinalIgnoreCase)) return VehicleTypes[i];
        return null;
    }

    public const int MaxIdLength = 20;

    /// <summary>
    /// Returns an error text, or null when the vehicle ID can be used.
    /// An ID is 1 to 20 characters: letters, digits, '-' and '_'. No spaces, so it is safe in links and easy to type in a search.
    /// </summary>
    public static string? ValidateId(string id)
    {
        if (id.Length == 0) return "Vehicle ID cannot be blank.";
        if (id.Length > MaxIdLength) return $"Vehicle ID can be at most {MaxIdLength} characters.";
        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            bool ok = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
            if (!ok) return $"Vehicle ID '{id}' has a character that is not allowed ('{c}'). Use letters, digits, '-' and '_' only.";
        }
        return null;
    }

    public static bool IsEmergencyType(string type) => string.Equals(type, "Ambulance", StringComparison.OrdinalIgnoreCase);
}
