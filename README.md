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
- **Writing setpoints**: change a holding register from the browser and watch the process respond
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
4. Add your own device with **Add device**: host or IP, port (usually 502), unit ID and register range.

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
