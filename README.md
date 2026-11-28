# Vehicle Queue Management, Traffic Signals and Traffic Density

This project holds five integrated modules in one program: Road & Intersection Management, Vehicle Generation and Queue Management, Vehicle Management (hash table, searching, status and tracking), Traffic Signal Management, and Traffic Density Monitoring.

The first module is one module taken out of the Traffic Flow Optimizer project and turned into its own program. It keeps the live four-way junction exactly as it was and adds the vehicle side: vehicles are generated, assigned to a road and lane, kept in queues, shown on the junction, and they wait and move.

It runs on .NET 10 (the same target as the original project). No NuGet packages, no internet, no database. Data is saved as JSON in the `data` folder.

## Run it

- Windows: double-click `RUN-WEB.bat`, or run `dotnet run --project src/VehicleQueue.Web`
- Linux or macOS: `./run-web.sh`
- Open http://localhost:5090
- Tests: `RUN-TESTS.bat` or `dotnet run --project tests/VehicleQueue.Tests` (84 checks, includes the road/network and vehicle management checks)

## What the module does

| Requirement | Where it is |
|---|---|
| Generate vehicles automatically | "Generate vehicles automatically" on the Live junction page, or the Vehicle generation page. Each step adds 0 to 12 vehicles per road (cars, bikes, trucks, buses) and lets 0 to 9 leave. Same seed gives the same run. |
| Add vehicles manually | "Add a vehicle" form on the Live junction and Vehicle queues pages. Blank ID gives an automatic one. Duplicate IDs are refused. |
| Assign vehicles to roads and lanes | Road and Lane drop-downs. Each road has a main lane (left, where ordinary vehicles queue) and an emergency lane (the centre, where the ambulance drives). Only emergency vehicles can use the emergency lane, and they must. |
| Maintain vehicle queues | One doubly linked list holds every waiting vehicle. A road's queue is its vehicles read from the head, first in first out. Queue capacity per road is a setting (default 100); a full queue turns arrivals away. |
| Display vehicles in the simulation | The junction canvas, plus a queue list for each arm (first 8 vehicles, front first). |
| Manage movement and waiting | Cars queue at red and cross on green in the junction animation. On the server, every vehicle still in line gains 10 s of waiting per step. Vehicles leave from the front. "Release front vehicle" does it by hand. |

## Module 1: Road & Intersection Management

Page: **Road & intersections**. The UI is `vq-pages-network.js`; API logic is `NetworkApi.cs`; graph operations are in `TrafficEngine.Network.cs`; graph data is stored in `network.json`.

| Requirement | Where it is |
|---|---|
| Add, update and remove roads | Road form and road table. Road records remain the same shared records used by queues, signals and density. Deleting a road also removes its vehicles, signal and graph connection. |
| Create and manage intersections | Intersection form and intersection cards; edit or delete an intersection. Deleting an intersection removes its attached graph edges. |
| Connect roads to intersections | Assign each road an endpoint pair (two different intersections). Each road has at most one graph connection; saving again updates that edge. |
| Assign road distances and weights | Distance in kilometres and a positive routing weight are stored on each graph edge. |
| Block and unblock roads | Road actions persist the blocked state. Blocked roads do not accept manual/generated new vehicles and are skipped by shortest-route planning. |
| Maintain the road network as a graph | Intersections are vertices and road connections are weighted undirected edges. The page shows the graph edges and uses Dijkstra's algorithm to find the minimum-weight route. |

The graph is persisted separately in `data/network.json`; road blocked status is saved with the shared road records in `data/roads.json`. Existing project data without `network.json` is upgraded on first launch with a small sample intersection network. The module's endpoints are under `/api/network`.

## Module: Vehicle Management

Pages: **Vehicle queues** (edit, type filter, type counts) and **Find a vehicle**. The server code is in `TrafficEngine.Search.cs`, `Hashing/HashTable.cs` and `Searching/VehicleSearch.cs`; the page is `vq-pages-search.js`.

| Requirement | How it is done |
|---|---|
| Maintain vehicle information | Every vehicle keeps ID, type, road, lane, arrival time, waiting time, status, departure time and movement track. A waiting vehicle's type and road can be changed (Edit button, `PUT /api/vehicles/{id}`). Moving to a blocked road or a full queue is refused. |
| Identify vehicle types | Car, Bike, Bus, Truck, Ambulance. Unknown types are refused, "bus" becomes "Bus". Only an Ambulance is an emergency vehicle. Counts per type are shown, and the junction draws each type with its own shape, size and pace. |
| Assign unique vehicle IDs | Blank ID gives V-0001, V-0002, ... Typed IDs: 1 to 20 letters, digits, `-` or `_`. Duplicates are refused ignoring case, also against vehicles that left recently. The hash table makes the check O(1). |
| Track vehicle movement | Each vehicle has a track: arrival, moved to another road, type changed, passed the junction or removed (with time, road and lane). Its place in the queue is shown on Find a vehicle. |
| Update vehicle status | Waiting, Passed (left the front and crossed) or Removed (taken out by hand, or deleted together with its road). Departed vehicles are kept in a ring of the last 300 (`departed.json`) so they can still be found. |
| Search vehicles | Exact ID: hash table, with a comparison against a linear search. Filters (ID contains, type, road, lane, status, minimum wait): sequential search, with naive pattern matching for "ID contains". |

| Structure | Used for | Cost |
|---|---|---|
| **Hash table** (`Hashing/HashTable.cs`, written by hand) | Vehicle ID to vehicle record, for all waiting vehicles and the recently departed ones. Separate chaining, polynomial hash, prime bucket count, grows at load factor 0.75. | Add, Find, Remove: O(1) average |
| **Searching** (`Searching/VehicleSearch.cs`) | Linear search by ID, linear filter search, naive pattern matching. | O(n), pattern O(n*m) |
| Circular doubly linked list | The ring of departed vehicles (oldest leaves from the head when full). | O(1) |

The waiting vehicles themselves stay in the one doubly linked list of Module 1 (the queue of a road and lane is its vehicles read from the head). Module 12's separate queue per road was not taken over, because Module 1 already does queue maintenance and the signal and density modules read that list.

API: `GET /api/vehicles?road=&lane=&type=&q=&status=&minWait=` (linear search), `GET /api/vehicles/{id}` (hash lookup), `PUT /api/vehicles/{id}`, `GET /api/departed`, `GET /api/hashtable`.

## Module: Traffic Signal Management

Page: **Traffic signals**. The server code is in `TrafficEngine.Signals.cs`, `SignalApi.cs` and `vq-pages-signals.js`.

| Requirement | Where it is |
|---|---|
| Manage traffic signals | Every road has one signal (S-01, S-02 and so on). The page lists all of them. |
| Control red, yellow and green lights | The Red, Yellow and Green buttons on each row. Green holds that signal green. Yellow ends the green that is showing and the cycle moves on. Red stops every signal until you return to automatic. A signal that is not green cannot be set to yellow, and a signal that is already red cannot be set to red. |
| Set fixed signal timings | "Fixed signal timings": a green time (5 to 120 s) and a yellow time (1 to 10 s, at most half the green) per signal, or the same for all signals. The timing diagram shows one cycle. |
| Manage signal switching | "Switch to next signal", and "Give the next green to" a chosen road. Both go through yellow and all-red and wait for the crossing to be empty. They are refused while the signals are held manually. "Return to automatic" ends a manual hold. |
| Maintain signal information | Location, installed date and notes for each signal, edited on the same page. Switch counts and last-change times are kept by the server. |
| Display current signal states | The "Current signal states" table: lamp, state, seconds left or until green, green, yellow and red times. It updates four times a second. |

How it fits together:

- The lamps change on the junction clock in the browser (`vq-junction-sim.js`), because that clock also waits for cars to clear the crossing. The Live junction page and the Traffic signals page read the same clock, so they always show the same colours.
- When a lamp changes colour, the page reports it to the server (`POST /api/signals/report`). The server keeps the last colour, counts how many times each signal turned green and when it last changed.
- The green time of a signal is the road's existing `currentGreen`. The vehicle generator, the junction and the signal page all read that one number, so a timing change shows up everywhere. The last part of the green is the yellow.
- The control mode (automatic or manual hold) is saved on the server in `signals.json` and carried out by the junction clock. An ambulance still takes priority; a manual hold pauses while it passes and then carries on.
- Only the four roads on the junction arms have a lamp. A road that is not on an arm shows OFF and cannot be controlled.

## Module: Traffic Density Monitoring

Page: **Traffic density**. The server code is in `TrafficEngine.Density.cs`, `DensityApi.cs` and `vq-pages-density.js`.

| Requirement | Where it is |
|---|---|
| Monitor vehicle counts | Vehicles per road, and a table by type (cars, bikes, buses, trucks, emergency lane). Counted from the real queue. |
| Calculate traffic density | Vehicles per kilometre of road (road length is a setting) and percent of the road's threshold. |
| Monitor queue lengths | Vehicles in the queue and the road space they take (vehicle length plus a 1.5 m gap), also as a percent of the road length. |
| Track waiting times | Average wait, longest wait and the number of vehicles waiting over 60 s, per road. The Trends chart shows how they change step by step. |
| Identify congested roads | The "Congested roads" list (roads classified HIGH, most crowded first) and a ranking of all roads. The ranking uses an insertion sort written by hand. |
| Classify traffic as low, medium or high | The rule the project already used: below 40% of the threshold is LOW, 40% up to 80% is MEDIUM, 80% or more is HIGH. The same level is shown on every page. |

Every simulation step saves a snapshot (counts, density, queue length and waits for every road). The snapshots are kept in a `CircularDoublyLinkedList` used as a ring: the newest goes to the tail and the oldest leaves from the head when the limit is reached (30 by default, set on the page). The threshold and length of each road can be changed under "Road settings".

## Speed and other choices stay when you change page

The junction clock used to be created again every time you opened the Live junction page, so the speed, the signal phase and the cars all started over. Now there is one clock for the whole site (`vq-runtime.js`). It keeps running while you look at other pages, and these choices are remembered, also after a reload: animation speed, play or pause, "Generate vehicles automatically", its interval, and which road is on which arm.

## The live junction

`vq-junction-sim.js` and the drawing code in `vq-junction-view.js` come from the original page (junction, zebra crossings, signal heads, countdowns, cars, ambulance, emergency banner). They look and move the same. The only additions are the signal hooks: a manual hold, switch commands, a per-signal yellow time, and the labels "HELD GREEN" and "manual hold". With no manual hold they behave exactly as before. The signal rules are the same: one arm at a time, clockwise, an all-red gap until the crossing is empty, keep left, ambulance priority.

The link between queue and picture is the same as in the original: the number of cars drawn on an arm is the road's load (100% of its threshold is 6 cars). The animation is a model; the queue, the waiting times and the congestion level are real server data.

## What is reused and what changed

Reused as it was: `FixedArray` (the road array), `DoublyLinkedList` and `CircularDoublyLinkedList` with their base classes, the congestion rule, the saved-data code, the junction simulation and drawing, the page helpers and the stylesheet.

Changed or new:

- Vehicle records now have a lane. In the original they were a separate list that did not change a road's count.
- A road's vehicle count and average wait are now worked out from its real queue. They can no longer be typed in.
- The simulation step creates and removes real vehicles. The arrival and departure formula is the original one. Waiting time per vehicle replaces the original road-level wait formula.
- Clearing an emergency also takes the ambulance out of the emergency lane.
- The junction clock is now shared by all pages (see above), and the Live junction page uses it instead of making its own.
- Roads have a length (`lengthMeters`). Older data files without it get the sample length.
- Left out because they belong to other modules: signal planning, reports, the array, sorting and linked-list labs, the console menu. Roads start with the same green time (`defaultGreen`, 20 s) and the Traffic signals page can change it.

## Pages

Road & intersections, Live junction, Traffic signals, Traffic density, Vehicle queues (roads table, type counts, add form, full vehicle list with filter, edit and remove), Find a vehicle (hash lookup by ID with movement track, filter search, recently departed vehicles, the hash table), Vehicle generation (run steps, generate now, seed, settings, reset), Event history.

## Module 1 API

`GET /api/network`, `POST /api/network/roads`, `PUT /api/network/roads/{id}`, `DELETE /api/network/roads/{id}`, `POST /api/network/roads/{id}/block`, `POST /api/network/roads/{id}/unblock`, `POST /api/network/intersections`, `PUT /api/network/intersections/{id}`, `DELETE /api/network/intersections/{id}`, `PUT /api/network/roads/{id}/connection`, `DELETE /api/network/roads/{id}/connection`, `GET /api/network/route?from=&to=`.

## API

`GET /api/state`, `GET /api/queues`, `GET /api/vehicles?road=&lane=`, `POST /api/vehicles`, `PUT /api/vehicles/{id}`, `GET /api/vehicles/{id}`, `GET /api/departed`, `GET /api/hashtable`, `DELETE /api/vehicles/{id}`, `POST /api/queues/{roadId}/release`, `POST /api/sim/step`, `POST /api/sim/generate`, `POST /api/sim/seed`, `POST /api/sim/limits`, `POST /api/sim/reset`, `POST /api/emergency/clear`, `GET /api/history`.

Signals: `GET /api/signals`, `POST /api/signals/{roadId}/timing`, `POST /api/signals/timing` (all), `POST /api/signals/{roadId}/info`, `POST /api/signals/{roadId}/light` (Red, Yellow, Green), `POST /api/signals/switch` (next, to), `POST /api/signals/control` (all-red, auto), `POST /api/signals/report`.

Density: `GET /api/density`, `GET /api/density/history?n=`, `POST /api/density/snapshot`, `DELETE /api/density/history`, `POST /api/density/history/capacity`, `POST /api/density/roads/{roadId}` (threshold and length).

The site has no login and listens on localhost only. Keep it that way.
