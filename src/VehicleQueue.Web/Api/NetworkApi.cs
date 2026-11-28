
using VehicleQueue.Models;
using VehicleQueue.Services;

namespace VehicleQueue.Web;

/// <summary>
/// Module 1: Road and intersection management
/// with weighted graph and shortest-route endpoints.
/// </summary>
public static class NetworkApi
{
    public static void Map(WebApplication app)
    {
        AppState state = app.Services.GetRequiredService<AppState>();

        RouteGroupBuilder api = app.MapGroup("/api/network");

        // Get the complete road network graph.
        api.MapGet("", () => state.Do(e =>
        {
            object[] intersections = e.Intersections.ToArray()
                .Select(x => new
                {
                    id = x.Id,
                    name = x.Name,
                    location = x.Location,
                    notes = x.Notes,
                    degree = e.Connections.ToArray()
                        .Count(c =>
                            c.FromIntersectionId == x.Id ||
                            c.ToIntersectionId == x.Id)
                })
                .Cast<object>()
                .ToArray();

            object[] roads = e.Roads.ToArray()
                .Select(r =>
                {
                    RoadConnection? connection = e.FindConnection(r.Id);

                    return (object)new
                    {
                        id = r.Id,
                        name = r.Name,
                        threshold = r.Threshold,
                        lengthMeters = r.LengthMeters,
                        blocked = r.IsBlocked,

                        connection = connection == null
                            ? null
                            : new
                            {
                                fromIntersectionId =
                                    connection.FromIntersectionId,

                                from = e.FindIntersection(
                                    connection.FromIntersectionId)?.Name,

                                toIntersectionId =
                                    connection.ToIntersectionId,

                                to = e.FindIntersection(
                                    connection.ToIntersectionId)?.Name,

                                distanceKm = connection.DistanceKm,
                                weight = connection.Weight
                            }
                    };
                })
                .ToArray();

            object[] edges = e.Connections.ToArray()
                .Select(c => (object)new
                {
                    roadId = c.RoadId,
                    road = e.FindRoad(c.RoadId)?.Name,
                    from = c.FromIntersectionId,
                    to = c.ToIntersectionId,
                    distanceKm = c.DistanceKm,
                    weight = c.Weight,
                    blocked = e.FindRoad(c.RoadId)?.IsBlocked ?? true
                })
                .ToArray();

            return new
            {
                graphType = "Weighted undirected graph",
                intersections,
                roads,
                edges,

                stats = new
                {
                    roadCount = e.Roads.Count,
                    intersectionCount = e.Intersections.Count,
                    connectedRoads = e.Connections.Count,
                    blockedRoads = e.Roads.ToArray()
                        .Count(x => x.IsBlocked)
                }
            };
        }));

        // Road management.
        api.MapPost("/roads", (RoadCreateReq request) =>
            state.Do(e => new
            {
                message = "Road created.",
                road = e.AddRoad(
                    request.Name,
                    request.Threshold,
                    request.LengthMeters)
            }));

        api.MapPut("/roads/{id:int}", (int id, RoadUpdateReq request) =>
            state.Do(e => new
            {
                message = "Road updated.",
                road = e.UpdateRoad(
                    id,
                    request.Name,
                    request.Threshold,
                    request.LengthMeters)
            }));

        api.MapDelete("/roads/{id:int}", (int id) =>
            state.Do(e =>
            {
                e.RemoveRoad(id);

                return new
                {
                    message = "Road deleted."
                };
            }));

        api.MapPost("/roads/{id:int}/block", (int id) =>
            state.Do(e =>
            {
                e.SetRoadBlocked(id, true);

                return new
                {
                    message = "Road blocked. New vehicles and route planning will avoid it."
                };
            }));

        api.MapPost("/roads/{id:int}/unblock", (int id) =>
            state.Do(e =>
            {
                e.SetRoadBlocked(id, false);

                return new
                {
                    message = "Road unblocked."
                };
            }));

        // Intersection management.
        api.MapPost("/intersections", (IntersectionReq request) =>
            state.Do(e => new
            {
                message = "Intersection created.",
                intersection = e.AddIntersection(
                    request.Name,
                    request.Location,
                    request.Notes)
            }));

        api.MapPut("/intersections/{id:int}", (int id, IntersectionReq request) =>
            state.Do(e => new
            {
                message = "Intersection updated.",
                intersection = e.UpdateIntersection(
                    id,
                    request.Name,
                    request.Location,
                    request.Notes)
            }));

        api.MapDelete("/intersections/{id:int}", (int id) =>
            state.Do(e =>
            {
                e.RemoveIntersection(id);

                return new
                {
                    message = "Intersection deleted; attached graph edges were removed."
                };
            }));

        // Connect or disconnect a road in the graph.
        api.MapPut("/roads/{id:int}/connection", (int id, ConnectionReq request) =>
            state.Do(e => new
            {
                message = "Road connected to the graph.",
                connection = e.ConnectRoad(
                    id,
                    request.FromIntersectionId,
                    request.ToIntersectionId,
                    request.DistanceKm,
                    request.Weight)
            }));

        api.MapDelete("/roads/{id:int}/connection", (int id) =>
            state.Do(e =>
            {
                e.DisconnectRoad(id);

                return new
                {
                    message = "Road disconnected."
                };
            }));

        // Find the shortest route by road weight.
        api.MapGet("/route", (int from, int to) =>
            state.Do(e => FindRoute(e, from, to)));
    }

    private static object FindRoute(
        TrafficEngine engine,
        int from,
        int to)
    {
        if (engine.FindIntersection(from) == null ||
            engine.FindIntersection(to) == null)
        {
            throw new KeyNotFoundException(
                "Start and destination intersections must exist.");
        }

        int[] intersectionIds = engine.Intersections.ToArray()
            .Select(x => x.Id)
            .ToArray();

        var distances = intersectionIds.ToDictionary(
            id => id,
            id => double.PositiveInfinity);

        var previous = new Dictionary<int, (int node, int road)>();

        var unvisited = new HashSet<int>(intersectionIds);

        distances[from] = 0;

        while (unvisited.Count > 0)
        {
            int current = unvisited
                .OrderBy(id => distances[id])
                .First();

            if (double.IsPositiveInfinity(distances[current]))
            {
                break;
            }

            unvisited.Remove(current);

            if (current == to)
            {
                break;
            }

            foreach (RoadConnection edge in engine.Connections.ToArray())
            {
                Road? road = engine.FindRoad(edge.RoadId);

                // Blocked roads are excluded from route planning.
                if (road == null || road.IsBlocked)
                {
                    continue;
                }

                int next = edge.FromIntersectionId == current
                    ? edge.ToIntersectionId
                    : edge.ToIntersectionId == current
                        ? edge.FromIntersectionId
                        : -1;

                if (next < 0 || !unvisited.Contains(next))
                {
                    continue;
                }

                double candidate =
                    distances[current] + edge.Weight;

                if (candidate < distances[next])
                {
                    distances[next] = candidate;

                    previous[next] = (
                        current,
                        edge.RoadId);
                }
            }
        }

        // No route exists.
        if (double.IsPositiveInfinity(distances[to]))
        {
            return new
            {
                found = false,
                message = "No available route; all connecting roads may be blocked or disconnected.",
                totalWeight = (double?)null,
                intersections = Array.Empty<object>(),
                roads = Array.Empty<object>()
            };
        }

        // Reconstruct the route.
        var pathIntersections = new List<int> { to };
        var pathRoads = new List<int>();

        int node = to;

        while (node != from)
        {
            var previousNode = previous[node];

            pathRoads.Add(previousNode.road);
            node = previousNode.node;

            pathIntersections.Add(node);
        }

        pathIntersections.Reverse();
        pathRoads.Reverse();

        return new
        {
            found = true,
            message = "Shortest route by weight found.",
            totalWeight = distances[to],

            intersections = pathIntersections
                .Select(id => new
                {
                    id,
                    name = engine.FindIntersection(id)!.Name
                })
                .ToArray(),

            roads = pathRoads
                .Select(id =>
                {
                    Road road = engine.FindRoad(id)!;
                    RoadConnection connection =
                        engine.FindConnection(id)!;

                    return new
                    {
                        id,
                        name = road.Name,
                        distanceKm = connection.DistanceKm,
                        weight = connection.Weight
                    };
                })
                .ToArray()
        };
    }
}
