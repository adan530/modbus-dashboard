using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

// Modbus TCP simulator: a small boiler-room controller with live-changing values.
// Supports function codes 03 (read holding), 04 (read input), 06 (write single), 16 (write multiple).

var port = int.TryParse(Environment.GetEnvironmentVariable("SIM_PORT"), out var p) ? p : 5020;
var bank = new RegisterBank();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

_ = Task.Run(() => bank.SimulateAsync(cts.Token));

var listener = new TcpListener(IPAddress.Any, port);
listener.Start();
Console.WriteLine($"Modbus TCP simulator listening on port {port} (unit id: any). Ctrl+C to stop.");
Console.WriteLine("Holding 40001 water temp x10 | 40002 pressure x100 | 40003 pump rpm | 40010 setpoint x10 (writable)");
Console.WriteLine("Input   30001 ambient temp x10 | 30002 flow l/min x10");

try
{
    while (!cts.IsCancellationRequested)
    {
        var client = await listener.AcceptTcpClientAsync(cts.Token);
        _ = Task.Run(() => HandleClientAsync(client, bank, cts.Token));
    }
}
catch (OperationCanceledException) { }
finally { listener.Stop(); }

static async Task HandleClientAsync(TcpClient client, RegisterBank bank, CancellationToken ct)
{
    var remote = client.Client.RemoteEndPoint;
    Console.WriteLine($"Client connected: {remote}");
    using (client)
    {
        var stream = client.GetStream();
        var header = new byte[7];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await stream.ReadExactlyAsync(header, ct);
                ushort transactionId = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(0));
                ushort protocolId = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2));
                ushort length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4));
                byte unitId = header[6];
                if (protocolId != 0 || length < 2 || length > 254) break;

                var pdu = new byte[length - 1];
                await stream.ReadExactlyAsync(pdu, ct);

                byte[] response = ModbusHandler.Handle(pdu, bank);
                var frame = new byte[7 + response.Length];
                BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(0), transactionId);
                BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), 0);
                BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), (ushort)(response.Length + 1));
                frame[6] = unitId;
                response.CopyTo(frame, 7);
                await stream.WriteAsync(frame, ct);
            }
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or OperationCanceledException) { }
    }
    Console.WriteLine($"Client disconnected: {remote}");
}

static class ModbusHandler
{
    const byte IllegalFunction = 0x01, IllegalAddress = 0x02, IllegalValue = 0x03;

    public static byte[] Handle(byte[] pdu, RegisterBank bank)
    {
        byte fc = pdu[0];
        try
        {
            switch (fc)
            {
                case 0x03:
                case 0x04:
                {
                    if (pdu.Length < 5) return Error(fc, IllegalValue);
                    ushort start = BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(1));
                    ushort count = BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(3));
                    if (count is 0 or > 125) return Error(fc, IllegalValue);
                    var values = bank.Read(fc == 0x03, start, count);
                    if (values is null) return Error(fc, IllegalAddress);
                    var res = new byte[2 + count * 2];
                    res[0] = fc;
                    res[1] = (byte)(count * 2);
                    for (int i = 0; i < count; i++)
                        BinaryPrimitives.WriteUInt16BigEndian(res.AsSpan(2 + i * 2), values[i]);
                    return res;
                }
                case 0x06:
                {
                    if (pdu.Length < 5) return Error(fc, IllegalValue);
                    ushort address = BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(1));
                    ushort value = BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(3));
                    if (!bank.Write(address, [value])) return Error(fc, IllegalAddress);
                    Console.WriteLine($"Write 4{address + 1:D4} = {value}");
                    return pdu[..5];
                }
                case 0x10:
                {
                    if (pdu.Length < 6) return Error(fc, IllegalValue);
                    ushort start = BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(1));
                    ushort count = BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(3));
                    byte byteCount = pdu[5];
                    if (count is 0 or > 123 || byteCount != count * 2 || pdu.Length < 6 + byteCount)
                        return Error(fc, IllegalValue);
                    var values = new ushort[count];
                    for (int i = 0; i < count; i++)
                        values[i] = BinaryPrimitives.ReadUInt16BigEndian(pdu.AsSpan(6 + i * 2));
                    if (!bank.Write(start, values)) return Error(fc, IllegalAddress);
                    Console.WriteLine($"Write {count} registers from 4{start + 1:D4}");
                    return pdu[..5];
                }
                default:
                    return Error(fc, IllegalFunction);
            }
        }
        catch (Exception)
        {
            return Error(fc, 0x04); // server device failure
        }
    }

    static byte[] Error(byte fc, byte code) => [(byte)(fc | 0x80), code];
}

sealed class RegisterBank
{
    public const int Size = 100;
    readonly ushort[] _holding = new ushort[Size];
    readonly ushort[] _input = new ushort[Size];
    readonly object _lock = new();
    readonly Random _rng = new();

    public RegisterBank()
    {
        _holding[0] = 684;  // water temperature, 68.4 °C
        _holding[1] = 210;  // pressure, 2.10 bar
        _holding[2] = 1450; // pump speed, rpm
        _holding[9] = 700;  // setpoint, 70.0 °C (writable)
        _input[0] = 215;    // ambient temperature, 21.5 °C
        _input[1] = 342;    // flow, 34.2 l/min
    }

    public ushort[]? Read(bool holding, int start, int count)
    {
        if (start < 0 || start + count > Size) return null;
        lock (_lock) return (holding ? _holding : _input).AsSpan(start, count).ToArray();
    }

    public bool Write(int start, ushort[] values)
    {
        if (start < 0 || start + values.Length > Size) return false;
        lock (_lock) values.CopyTo(_holding, start);
        return true;
    }

    public async Task SimulateAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            lock (_lock)
            {
                // Water temperature drifts toward the setpoint with a little noise.
                double temp = _holding[0], target = _holding[9];
                temp += (target - temp) * 0.05 + _rng.Next(-4, 5);
                _holding[0] = (ushort)Math.Clamp(temp, 0, 1200);

                // Pump works harder while the water is below the setpoint.
                double rpm = 1200 + Math.Clamp((target - temp) * 8, 0, 800) + _rng.Next(-20, 21);
                _holding[2] = (ushort)rpm;

                _holding[1] = (ushort)Math.Clamp(_holding[1] + _rng.Next(-2, 3), 180, 240);
                _input[0] = (ushort)Math.Clamp(_input[0] + _rng.Next(-1, 2), 190, 250);
                _input[1] = (ushort)Math.Clamp(rpm / 42.0 * 10 + _rng.Next(-3, 4), 0, 1000);
            }
        }
    }
}
