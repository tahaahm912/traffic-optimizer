using VehicleQueue.Tests;

Harness.Section("Vehicle generation");
GenerationTests.Run();
Harness.Section("Queues and lanes");
QueueTests.Run();
Harness.Section("Movement and waiting");
MovementTests.Run();
Harness.Section("Traffic signal management");
SignalTests.Run();
Harness.Section("Traffic density monitoring");
DensityTests.Run();
Harness.Section("Road and intersection management");
NetworkTests.Run();
Harness.Section("Vehicle management: queue and hash table");
VehicleManagementTests.RunQueue();
VehicleManagementTests.RunHash();
Harness.Section("Vehicle management: searching");
VehicleManagementTests.RunSearch();
Harness.Section("Vehicle management: types, IDs, status, tracking, update");
VehicleManagementTests.RunVehicles();
Harness.Section("Persistence");
PersistenceTests.Run();

Console.WriteLine($"\nTotal: {Harness.Passed + Harness.Failed}   Passed: {Harness.Passed}   Failed: {Harness.Failed}");
return Harness.Failed == 0 ? 0 : 1;
