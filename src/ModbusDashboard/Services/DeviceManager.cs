using System.Globalization;

namespace ModbusDashboard.Services;

public enum RegisterType { Holding, Input }

public enum DeviceStatus { Connecting, Online, Error, Stopped }

public sealed class RegisterLabel
{
    public string Name { get; set; } = "";
    public double Scale { get; set; } = 1;
    public string Unit { get; set; } = "";
    /// <summary>Lowest and highest normal value, after scaling. Leave out for no limit.</summary>
    public double? Min { get; set; }
    public double? Max { get; set; }

    /// <summary>The limits as text, such as "1 to 3 bar", or null when none are set.</summary>
    public string? Limits => (Min, Max) switch
    {
        (null, null) => null,
        (_, null) => $"at least {Text(Min)}",
        (null, _) => $"at most {Text(Max)}",
        _ => $"{Min?.ToString(CultureInfo.InvariantCulture)} to {Text(Max)}"
    };

    /// <summary>What is wrong with a raw value, such as "above its limit of 3 bar", or null when it is fine.</summary>
    public string? Warning(double raw)
    {
        var value = Math.Round(raw * Scale, 6);
        if (value < Min || value > Max)
            return $"{(value < Min ? "below" : "above")} its limit of {Text(value < Min ? Min : Max)}";
        return null;
    }

    string Text(double? limit) => $"{limit?.ToString(CultureInfo.InvariantCulture)} {Unit}".Trim();
}

public sealed class DeviceConfig
{
    public string Name { get; set; } = "Device";
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 502;
    public byte UnitId { get; set; } = 1;
    public RegisterType RegisterType { get; set; } = RegisterType.Holding;
    public ushort StartAddress { get; set; }
    public ushort Count { get; set; } = 10;
    public int PollIntervalMs { get; set; } = 1000;
    public Dictionary<int, RegisterLabel> Labels { get; set; } = new();
}

public sealed record Sample(DateTime Time, ushort Value);

/// <summary>A configured device, its latest values and a short history per register.</summary>
public sealed class Device
{
    public const int HistoryLength = 120;

    public Guid Id { get; } = Guid.NewGuid();
    public required DeviceConfig Config { get; init; }
    public DeviceStatus Status { get; internal set; } = DeviceStatus.Connecting;
    public string? LastError { get; internal set; }
    public DateTime? LastUpdated { get; internal set; }
    public ushort[] Values { get; internal set; } = [];

    internal readonly Dictionary<int, Queue<Sample>> History = new();
    internal ModbusTcpClient? Client;
    internal CancellationTokenSource? Cts;

    /// <summary>Address as shown in device manuals: 40001-based for holding, 30001-based for input registers.</summary>
    public int DisplayAddress(int offset) =>
        (Config.RegisterType == RegisterType.Holding ? 40001 : 30001) + Config.StartAddress + offset;

    public RegisterLabel? Label(int offset) =>
        Config.Labels.TryGetValue(Config.StartAddress + offset, out var l) ? l : null;

    public IReadOnlyList<Sample> GetHistory(int offset)
    {
        lock (History) return History.TryGetValue(offset, out var q) ? q.ToArray() : [];
    }
}

/// <summary>Owns all devices and polls each one on its own interval.</summary>
public sealed class DeviceManager : IAsyncDisposable
{
    readonly List<Device> _devices = new();
    readonly ILogger<DeviceManager> _log;

    public event Action? Changed;

    public DeviceManager(IConfiguration config, ILogger<DeviceManager> log)
    {
        _log = log;
        var seed = config.GetSection("Modbus:DefaultDevice").Get<DeviceConfig>();
        if (seed is not null) Add(seed);
    }

    public IReadOnlyList<Device> Devices
    {
        get { lock (_devices) return _devices.ToList(); }
    }

    public Device Add(DeviceConfig config)
    {
        var device = new Device { Config = config };
        lock (_devices) _devices.Add(device);
        Start(device);
        Changed?.Invoke();
        return device;
    }

    public async Task RemoveAsync(Guid id)
    {
        Device? device;
        lock (_devices)
        {
            device = _devices.FirstOrDefault(d => d.Id == id);
            if (device is null) return;
            _devices.Remove(device);
        }
        await StopAsync(device);
        Changed?.Invoke();
    }

    public async Task WriteRegisterAsync(Guid id, ushort address, ushort value)
    {
        var device = Devices.FirstOrDefault(d => d.Id == id) ?? throw new InvalidOperationException("Device not found.");
        if (device.Config.RegisterType != RegisterType.Holding)
            throw new InvalidOperationException("Only holding registers can be written.");
        if (device.Client is null) throw new InvalidOperationException("Device is not running.");
        await device.Client.WriteSingleRegisterAsync(address, value);
        _log.LogInformation("Wrote {Value} to register {Address} on {Device}", value, address, device.Config.Name);
    }

    void Start(Device device)
    {
        var c = device.Config;
        device.Client = new ModbusTcpClient(c.Host, c.Port, c.UnitId);
        device.Cts = new CancellationTokenSource();
        _ = Task.Run(() => PollLoopAsync(device, device.Cts.Token));
    }

    async Task PollLoopAsync(Device device, CancellationToken ct)
    {
        var c = device.Config;
        var interval = TimeSpan.FromMilliseconds(Math.Max(200, c.PollIntervalMs));
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                var values = c.RegisterType == RegisterType.Holding
                    ? await device.Client!.ReadHoldingRegistersAsync(c.StartAddress, c.Count, ct)
                    : await device.Client!.ReadInputRegistersAsync(c.StartAddress, c.Count, ct);

                var now = DateTime.Now;
                lock (device.History)
                {
                    for (int i = 0; i < values.Length; i++)
                    {
                        if (!device.History.TryGetValue(i, out var q))
                            device.History[i] = q = new Queue<Sample>(Device.HistoryLength);
                        q.Enqueue(new Sample(now, values[i]));
                        while (q.Count > Device.HistoryLength) q.Dequeue();
                    }
                }
                device.Values = values;
                device.LastUpdated = now;
                device.LastError = null;
                device.Status = DeviceStatus.Online;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (device.LastError != ex.Message)
                    _log.LogWarning("Polling {Device} failed: {Error}", c.Name, ex.Message);
                device.Status = DeviceStatus.Error;
                device.LastError = ex.Message;
            }
            Changed?.Invoke();
        }
        while (await WaitAsync(timer, ct));
    }

    static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    static async Task StopAsync(Device device)
    {
        device.Cts?.Cancel();
        if (device.Client is not null) await device.Client.DisposeAsync();
        device.Status = DeviceStatus.Stopped;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var d in Devices) await StopAsync(d);
    }
}
