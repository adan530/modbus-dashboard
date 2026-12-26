# Modbus Dashboard

A live web dashboard for Modbus TCP devices, built with .NET 10 and Blazor Server.
It polls holding or input registers from PLCs, meters and controllers, shows the values
in a table and a live chart, and writes new values back to the device.

A built-in Modbus TCP simulator (a small "boiler room" controller) means the whole demo
runs on any laptop with **no hardware**.

![Dashboard screenshot](docs/screenshot.png)

## What it demonstrates

- **Modbus TCP from scratch**: function codes 03, 04, 06 and 16, MBAP framing,
  device exception codes and timeouts, with no third-party Modbus library
- **Live web UI**: Blazor Server pushes new readings to the browser every poll, no page refresh
- **Robust polling**: each device polls on its own interval, shows clear errors when a device
  is unreachable, and reconnects by itself when it comes back
- **Warnings**: give a register a lowest and highest normal value, and its row turns red when the
  value goes outside. The AI mentions it too
- **Writing setpoints**: change a holding register from the browser and watch the process respond
- **AI integration**: ask a question in plain English and get an answer based on
  the live readings, using a local model or any OpenAI-compatible service
- **Deployment**: one `docker compose up` starts the simulator and the dashboard

## Run it

### With Docker

```bash
docker compose up --build
```

Open http://localhost:8080.

### Without Docker (needs the .NET 10 SDK)

```bash
bash run.sh
```

Open http://localhost:8080. Press Ctrl+C to stop.

## Try it

1. The simulator device is added automatically and starts polling registers 40001–40010.
2. Click **Water temperature** to chart it.
3. Under **Write a register**, pick **40010 · Setpoint**, enter `750` (75.0 °C) and press **Write**.
   The water temperature climbs toward the new setpoint and the pump speeds up.
4. To see a warning, write `950` (95.0 °C) to the setpoint. The water temperature passes its limit of
   90 °C and its row turns red. Limits are `Min` and `Max` in `appsettings.json`.
5. Add your own device with **Add device**: host or IP, port (usually 502), unit ID and register range.

## Ask about a device (AI)

![AI answer about a temperature rise](docs/screenshot-ai.png)

The dashboard works without this. To try it for free, with nothing sent off your computer:

1. Install [Ollama](https://ollama.com) and run `ollama pull llama3.2`.
2. Start the dashboard, change the setpoint, wait 30 seconds, and ask
   *Why did the water temperature change?*

How it works:

- The app works out the facts itself: trends, what changed and when, and the likely reason
  (a setpoint in the same unit that was moved the same way). Small models are unreliable
  at arithmetic and invent causes, so the model only puts these facts into words.
- When the readings don't show a reason, the answer says so.
- **Readings the AI was given** under each answer shows exactly what was sent.
- The AI has no way to write to a device.

To use another OpenAI-compatible service, set these environment variables. The readings
you ask about are then sent to that service. Never put the key in `appsettings.json`.

```
AI__BaseUrl=https://api.openai.com/v1
AI__Model=<model name>
AI__ApiKey=<your key>
```

If a service rejects `temperature`, remove `Temperature` from `appsettings.json`.

With Docker, use `AI_BASE_URL`, `AI_MODEL` and `AI_API_KEY` instead.

## Simulator registers

| Register | Meaning | Scale | Writable |
| --- | --- | --- | --- |
| 40001 | Water temperature | ×0.1 °C | no (simulated) |
| 40002 | Pressure | ×0.01 bar | no (simulated) |
| 40003 | Pump speed | rpm | no (simulated) |
| 40010 | Temperature setpoint | ×0.1 °C | yes |
| 30001 | Ambient temperature (input) | ×0.1 °C | no |
| 30002 | Flow (input) | ×0.1 l/min | no |

## Project layout

```
src/ModbusDashboard/   Blazor Server web app
  Services/ModbusTcpClient.cs   Modbus TCP client (FC 03, 04, 06)
  Services/DeviceManager.cs     Per-device polling, history, writes
  Services/DeviceSnapshot.cs    Turns readings into short facts for the AI
  Services/AskService.cs        Sends the question and facts to the AI
  Components/Pages/Home.razor   Dashboard page
  Components/LineChart.razor    Dependency-free SVG chart
src/ModbusSimulator/   Console app: Modbus TCP server with simulated process values
docker-compose.yml     Runs both services
```

## Configuration

The default device and register labels live in `src/ModbusDashboard/appsettings.json`
under `Modbus:DefaultDevice`. Override them with environment variables, for example
`Modbus__DefaultDevice__Host=192.168.1.50`.

## Related

[Modbus Toolkit](https://modbus-toolkit.pages.dev/): a free [CRC-16 calculator](https://modbus-toolkit.pages.dev/modbus-crc) and [register converter](https://modbus-toolkit.pages.dev/modbus-register-converter).
