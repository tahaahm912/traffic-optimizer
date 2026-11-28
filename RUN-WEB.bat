@echo off
cd /d "%~dp0"
echo Starting at http://localhost:5090  (press Ctrl+C to stop)
start "" http://localhost:5090
dotnet run --project src\VehicleQueue.Web\VehicleQueue.Web.csproj
