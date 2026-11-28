#!/bin/sh
cd "$(dirname "$0")"
dotnet run --project src/VehicleQueue.Web/VehicleQueue.Web.csproj
