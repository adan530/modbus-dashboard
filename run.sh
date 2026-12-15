#!/usr/bin/env bash
# Run the demo without Docker: starts the simulator, then the dashboard on http://localhost:8080
set -e
cd "$(dirname "$0")"

dotnet build ModbusDashboard.slnx -v quiet
dotnet run --project src/ModbusSimulator --no-build &
SIM_PID=$!
trap 'kill $SIM_PID 2>/dev/null' EXIT

sleep 1
echo "Dashboard: http://localhost:8080  (Ctrl+C to stop both)"
dotnet run --project src/ModbusDashboard --no-build --launch-profile http
