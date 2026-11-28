using VehicleQueue.Persistence;
using VehicleQueue.Services;

namespace VehicleQueue.Web;

/// <summary>One shared engine for the whole site. Every request takes the lock, runs, and saves if anything changed.</summary>
public sealed class AppState
{
    public TrafficEngine Engine { get; } = new TrafficEngine();
    public DataStore Store { get; }
    public string LoadMessages { get; }
    private readonly object gate = new object();

    public AppState()
    {
        Store = new DataStore(DataStore.FindRoot());
        bool usedDefaults = Store.Load(Engine);
        LoadMessages = Store.Messages.ToString();
        if (usedDefaults || Engine.Dirty)
        {
            Engine.Log(0, "System", "Started with sample or default data");
            Store.Save(Engine);
        }
    }

    public T Do<T>(Func<TrafficEngine, T> action)
    {
        lock (gate)
        {
            T result = action(Engine);
            if (Engine.Dirty) Store.Save(Engine);
            return result;
        }
    }
}
