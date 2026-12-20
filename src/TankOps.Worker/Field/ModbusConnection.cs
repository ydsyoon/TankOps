using System.Net;
using FluentModbus;

namespace TankOps.Worker.Field;

/// <summary>끊기면 다음 호출에서 다시 연결하는 Modbus TCP 클라이언트 래퍼.</summary>
internal sealed class ModbusConnection(string host, int port) : IDisposable
{
    private ModbusTcpClient? _client;

    public async Task<ModbusTcpClient> GetAsync(CancellationToken ct)
    {
        if (_client is { IsConnected: true })
        {
            return _client;
        }

        _client?.Dispose();
        var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        var ip = addresses.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? addresses[0];
        var client = new ModbusTcpClient { ConnectTimeout = 3000, ReadTimeout = 3000, WriteTimeout = 3000 };
        client.Connect(new IPEndPoint(ip, port), ModbusEndianness.BigEndian);
        _client = client;
        return client;
    }

    public void Reset()
    {
        _client?.Dispose();
        _client = null;
    }

    public void Dispose() => Reset();
}
