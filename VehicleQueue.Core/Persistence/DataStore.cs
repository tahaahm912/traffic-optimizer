using System.Text.Json;
using VehicleQueue.Arrays;
using VehicleQueue.Models;
using VehicleQueue.Services;

namespace VehicleQueue.Persistence;

/// <summary>
/// Saves and loads settings, roads, waiting vehicles, departed vehicles and history as JSON files in the data folder.
/// A missing file means "use sample data". A corrupt or invalid file is copied to a .bad-TIMESTAMP backup
/// first, then replaced in memory by defaults. Nothing is overwritten before the backup exists.
/// </summary>
public sealed class DataStore
{
    public string DataDir { get; }
    public System.Text.StringBuilder Messages = new System.Text.StringBuilder();

    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { WriteIndented = true };

    public DataStore(string root)
    {
        DataDir = Path.Combine(root, "data");
        Directory.CreateDirectory(DataDir);
    }

    public static string FindRoot()
    {
        string? env = Environment.GetEnvironmentVariable("VQ_ROOT");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VehicleQueueManagement.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    private string P(string name) => Path.Combine(DataDir, name);

    private enum Status { Missing, Ok, Corrupt }

    private Status Read<T>(string file, out T? value)
    {
        value = default;
        string path = P(file);
        if (!File.Exists(path)) return Status.Missing;
        try
        {
            string text = File.ReadAllText(path);
            value = JsonSerializer.Deserialize<T>(text, Options);
            if (value == null) throw new JsonException("File is empty or null.");
            return Status.Ok;
        }
        catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException)
        {
            Backup(file, ex.Message);
            value = default;
            return Status.Corrupt;
        }
    }

    private void Backup(string file, string reason)
    {
        string src = P(file);
        string dst = src + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        try { File.Copy(src, dst, true); } catch { /* backup is best effort, message below says so */ }
        Messages.AppendLine($"{file} could not be used ({reason}). A copy was kept as {Path.GetFileName(dst)}. Defaults are used instead.");
    }

    /// <summary>Fills the engine from disk. Returns true if any sample or default data had to be used.</summary>
    public bool Load(TrafficEngine e)
    {
        bool usedDefaults = false;

        AppSettings? s;
        Status st = Read("settings.json", out s);
        if (st == Status.Ok && s != null && TrafficRules.ValidateSettings(s) == null) e.Settings = s;
        else
        {
            if (st == Status.Ok) Backup("settings.json", "values failed validation");
            e.Settings = new AppSettings();
            usedDefaults = true;
        }
        e.ReseedRandom();

        Road[]? roads;
        st = Read("roads.json", out roads);
        string? roadProblem = st == Status.Ok ? ValidateRoads(roads!) : null;
        if (st == Status.Ok && roadProblem == null)
        {
            int cap = Math.Max(TrafficEngine.DefaultCapacity, roads!.Length);
            e.Roads = new FixedArray<Road>(cap);
            for (int i = 0; i < roads.Length; i++) e.Roads.Add(roads[i]);
        }
        else
        {
            if (st == Status.Ok) Backup("roads.json", roadProblem!);
            e.LoadSampleData();      // also makes the sample queues, so the saved vehicle file is not read
            usedDefaults = true;
            roads = null;
        }

        if (roads != null)
        {
            VehicleRecord[]? vehicles;
            st = Read("vehicles.json", out vehicles);
            if (st == Status.Ok)
            {
                int skipped = 0;
                string firstProblem = "";
                for (int i = 0; i < vehicles!.Length; i++)
                {
                    string? problem = e.RestoreWaiting(vehicles[i]);
                    if (problem != null) { skipped++; if (firstProblem.Length == 0) firstProblem = problem; }
                }
                if (skipped > 0) Backup("vehicles.json", $"{skipped} invalid or duplicate record(s) skipped, first: {firstProblem}");
            }
            VehicleRecord[]? departed;
            st = Read("departed.json", out departed);
            if (st == Status.Ok)
            {
                int skipped = 0;
                for (int i = 0; i < departed!.Length; i++) if (e.RestoreDeparted(departed[i]) != null) skipped++;
                if (skipped > 0) Backup("departed.json", $"{skipped} invalid or duplicate record(s) skipped");
            }
            e.SyncRoads(false);
            int emg = e.Vehicles.FindIndex(x => x.Lane == Lanes.Emergency);
            if (emg >= 0) e.Emergency = new EmergencyState { RoadId = e.Vehicles.GetAt(emg).RoadId, VehicleId = e.Vehicles.GetAt(emg).VehicleId, Since = DateTime.Now };

            // roads from an older file have no length yet
            e.EnsureRoadLengths();
            LoadSignals(e);
            LoadDensity(e);
        }

        // Module 1 road/intersection graph is stored independently from queue state.
        RoadNetworkData? network;
        Status networkStatus = Read("network.json", out network);
        if (networkStatus == Status.Ok) e.LoadNetwork(network);
        else e.CreateSampleNetworkIfEmpty();
        bool networkNeedsSave = networkStatus != Status.Ok;

        TrafficEvent[]? events;
        st = Read("history.json", out events);
        if (st == Status.Ok)
            for (int i = 0; i < events!.Length; i++) e.History.InsertLast(events[i]);
        while (e.History.Count > e.Settings.HistoryCapacity) e.History.DeleteFirst();

        e.Dirty = networkNeedsSave;
        return usedDefaults;
    }

    /// <summary>Signals: one per road. A missing file means default signals. A broken file is backed up and replaced by defaults.</summary>
    private void LoadSignals(TrafficEngine e)
    {
        SignalFile? file;
        Status st = Read("signals.json", out file);
        string? problem = null;
        if (st == Status.Ok)
        {
            SignalRecord[] list = file!.Signals ?? Array.Empty<SignalRecord>();
            for (int i = 0; i < list.Length && problem == null; i++)
            {
                SignalRecord sg = list[i];
                if (sg == null) problem = "empty signal entry";
                else if (e.FindRoad(sg.RoadId) == null) problem = $"signal {i + 1} points at a road that does not exist";
                else if (sg.YellowSeconds < TrafficRules.MinYellow || sg.YellowSeconds > TrafficRules.MaxYellow) problem = $"signal for road {sg.RoadId} has an invalid yellow time";
                else if (sg.SwitchCount < 0) problem = $"signal for road {sg.RoadId} has a negative switch count";
                else for (int j = 0; j < i; j++) if (list[j].RoadId == sg.RoadId) problem = $"two signals for road {sg.RoadId}";
            }
            if (problem == null)
            {
                e.Signals = new FixedArray<SignalRecord>(Math.Max(TrafficEngine.DefaultCapacity, list.Length));
                for (int i = 0; i < list.Length; i++) { list[i].State = "Off"; e.Signals.Add(list[i]); }
                e.Control = file.Control ?? new SignalControl();
            }
            else Backup("signals.json", problem);
        }
        if (st != Status.Ok || problem != null) e.Signals = new FixedArray<SignalRecord>(TrafficEngine.DefaultCapacity);
        e.EnsureSignals();
    }

    /// <summary>Density snapshots. A missing or broken file just starts an empty history.</summary>
    private void LoadDensity(TrafficEngine e)
    {
        DensitySnapshot[]? snaps;
        Status st = Read("density.json", out snaps);
        if (st == Status.Ok)
            for (int i = 0; i < snaps!.Length; i++)
                if (snaps[i] != null && snaps[i].Roads != null) e.DensityLog.InsertLast(snaps[i]);
        while (e.DensityLog.Count > e.Settings.DensityHistoryCapacity) e.DensityLog.DeleteFirst();
        if (e.DensityLog.IsEmpty) e.RecordDensity();
    }

    private static string? ValidateRoads(Road[] roads)
    {
        if (roads.Length == 0) return "no roads in file";
        for (int i = 0; i < roads.Length; i++)
        {
            Road r = roads[i];
            if (r == null) return "empty road entry";
            if (r.Id <= 0) return $"road {i + 1} has an invalid ID";
            if (string.IsNullOrWhiteSpace(r.Name)) return $"road {r.Id} has no name";
            if (r.Threshold <= 0) return $"road {r.Id} has a threshold of zero or less";
            if (r.CurrentGreen < 0) return $"road {r.Id} has a negative green time";
            if (r.LengthMeters < 0) return $"road {r.Id} has a negative length";
            for (int j = 0; j < i; j++)
                if (roads[j].Id == r.Id) return $"duplicate road ID {r.Id}";
        }
        return null;
    }

    private void WriteAtomic(string file, string json)
    {
        string path = P(file);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, true);
    }

    public void Save(TrafficEngine e)
    {
        WriteAtomic("settings.json", JsonSerializer.Serialize(e.Settings, Options));
        WriteAtomic("roads.json", JsonSerializer.Serialize(e.Roads.ToArray(), Options));
        WriteAtomic("vehicles.json", JsonSerializer.Serialize(e.Vehicles.ToArray(), Options));
        WriteAtomic("departed.json", JsonSerializer.Serialize(e.Departed.ToArray(), Options));
        WriteAtomic("history.json", JsonSerializer.Serialize(e.History.ToArray(), Options));
        WriteAtomic("signals.json", JsonSerializer.Serialize(new SignalFile { Control = e.Control, Signals = e.Signals.ToArray() }, Options));
        WriteAtomic("density.json", JsonSerializer.Serialize(e.DensityLog.ToArray(), Options));
        WriteAtomic("network.json", JsonSerializer.Serialize(e.NetworkSnapshot(), Options));
        e.Dirty = false;
    }
}
