using System.Buffers.Binary;
using System.Net.Sockets;

namespace ModbusDashboard.Services;

/// <summary>Minimal Modbus TCP client: function codes 03, 04 and 06.</summary>
public sealed class ModbusTcpClient : IAsyncDisposable
{
    readonly string _host;
    readonly int _port;
    readonly byte _unitId;
    readonly TimeSpan _timeout;
    readonly SemaphoreSlim _gate = new(1, 1);
    TcpClient? _tcp;
    NetworkStream? _stream;
    ushort _transactionId;

    public ModbusTcpClient(string host, int port, byte unitId, TimeSpan? timeout = null)
    {
        _host = host;
        _port = port;
        _unitId = unitId;
        _timeout = timeout ?? TimeSpan.FromSeconds(3);
    }

    public bool IsConnected => _tcp?.Connected == true;

    public Task<ushort[]> ReadHoldingRegistersAsync(ushort start, ushort count, CancellationToken ct = default)
        => ReadAsync(0x03, start, count, ct);

    public Task<ushort[]> ReadInputRegistersAsync(ushort start, ushort count, CancellationToken ct = default)
        => ReadAsync(0x04, start, count, ct);

    public async Task WriteSingleRegisterAsync(ushort address, ushort value, CancellationToken ct = default)
    {
        var pdu = new byte[5];
        pdu[0] = 0x06;
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(1), address);
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(3), value);
        var response = await SendAsync(pdu, ct);
        if (response.Length < 5 || !response.AsSpan(0, 5).SequenceEqual(pdu))
            throw new ModbusException("Unexpected response to write request.");
    }

    async Task<ushort[]> ReadAsync(byte functionCode, ushort start, ushort count, CancellationToken ct)
    {
        if (count is 0 or > 125) throw new ArgumentOutOfRangeException(nameof(count), "Count must be 1–125.");
        var pdu = new byte[5];
        pdu[0] = functionCode;
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(1), start);
        BinaryPrimitives.WriteUInt16BigEndian(pdu.AsSpan(3), count);
        var response = await SendAsync(pdu, ct);
        if (response.Length < 2 || response[1] != count * 2 || response.Length < 2 + count * 2)
            throw new ModbusException("Response length does not match the request.");
        var values = new ushort[count];
        for (int i = 0; i < count; i++)
            values[i] = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(2 + i * 2));
        return values;
    }

    async Task<byte[]> SendAsync(byte[] pdu, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_timeout);
            try
            {
                await EnsureConnectedAsync(timeout.Token);
                ushort tid = unchecked(++_transactionId);
                var frame = new byte[7 + pdu.Length];
                BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(0), tid);
                BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(2), 0);
                BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), (ushort)(pdu.Length + 1));
                frame[6] = _unitId;
                pdu.CopyTo(frame, 7);
                await _stream!.WriteAsync(frame, timeout.Token);

                var header = new byte[7];
                await _stream.ReadExactlyAsync(header, timeout.Token);
                ushort length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4));
                if (BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(0)) != tid || length < 2)
                    throw new ModbusException("Invalid response header.");
                var body = new byte[length - 1];
                await _stream.ReadExactlyAsync(body, timeout.Token);

                if ((body[0] & 0x80) != 0)
                    throw new ModbusException(DescribeException(body.Length > 1 ? body[1] : (byte)0));
                return body;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Disconnect();
                throw new ModbusException($"No response from {_host}:{_port} within {_timeout.TotalSeconds:0} s.");
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                Disconnect();
                throw new ModbusException($"Cannot reach {_host}:{_port} ({ex.Message}).");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    async Task EnsureConnectedAsync(CancellationToken ct)
    {
        if (IsConnected && _stream is not null) return;
        Disconnect();
        _tcp = new TcpClient { NoDelay = true };
        await _tcp.ConnectAsync(_host, _port, ct);
        _stream = _tcp.GetStream();
    }

    void Disconnect()
    {
        _stream?.Dispose();
        _tcp?.Dispose();
        _stream = null;
        _tcp = null;
    }

    static string DescribeException(byte code) => code switch
    {
        0x01 => "Device error 01: illegal function.",
        0x02 => "Device error 02: illegal data address (register not available).",
        0x03 => "Device error 03: illegal data value.",
        0x04 => "Device error 04: server device failure.",
        0x06 => "Device error 06: device busy.",
        _ => $"Device error {code:X2}."
    };

    public ValueTask DisposeAsync()
    {
        Disconnect();
        _gate.Dispose();
        return ValueTask.CompletedTask;
    }
}

public sealed class ModbusException(string message) : Exception(message);
