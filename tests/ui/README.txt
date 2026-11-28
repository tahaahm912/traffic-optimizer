Optional tests for the web page. They need Node.js 18 or newer.

No server needed (no npm packages either):
    node junction-sim-test.js     84 checks on the junction: signals, crossing rule, ambulance priority, manual hold and switching, vehicle types

With the server running on an EMPTY data folder (the test adds vehicles and resets the data):
    Windows (cmd):   set VQ_ROOT=%TEMP%\vq-ui-test && dotnet run --project ..\..\src\VehicleQueue.Web
    Linux or macOS:  VQ_ROOT=/tmp/vq-ui-test dotnet run --project ../../src/VehicleQueue.Web
Then, in this folder:
    npm install
    npm test          55 checks: every page, adding a vehicle, lanes, release, ambulance, automatic generation, Find a vehicle (hash lookup, filters, edit)
    node modules-test.js   69 checks: speed kept between pages, traffic signals (timing, red/yellow/green control, switching,
                      information), traffic density (counts, density, queues, waits, congestion, history)
(restart the server on an empty data folder before each of the two test files)

Module 1 road/intersection API and page smoke test (run against a disposable data folder):
  node network-test.js

