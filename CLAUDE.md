# modbus-dashboard

Portfolio project for freelance clients. Shows: industrial protocols (Modbus TCP),
.NET web development (Blazor Server), and Docker deployment.

## Stack
- .NET 10, Blazor Server (interactive server render mode), C#
- No NuGet packages: Modbus TCP client and simulator are hand-written
- Docker + docker-compose; `run.sh` runs both apps without Docker

## Layout
- `src/ModbusDashboard`: web app. `Services/ModbusTcpClient.cs` (FC 03/04/06),
  `Services/DeviceManager.cs` (polling, history, writes), `Components/Pages/Home.razor`,
  `Services/DeviceSnapshot.cs` + `Services/AskService.cs` + `Components/AskPanel.razor` (AI questions, read-only),
  `Components/LineChart.razor` (SVG chart)
- `src/ModbusSimulator`: console Modbus TCP server on port 5020 (FC 03/04/06/16)

## Rules
- Simple architecture: no microservices, no auth, no database in v1
- Small commits with short messages (e.g. "add register polling")
- `docker compose up` and `bash run.sh` must both give a working demo with zero hardware
- README is for clients: what it does, screenshot, how to run, what it demonstrates
- Never include code, names or details from my employer
- Ask before adding new dependencies

## Ideas for v2
- CSV export of logged values
- Alarm thresholds per register with a coloured state
- Modbus RTU over serial (USB-to-RS485)
- Float32 / int32 values spread over two registers
