using System.Net.Sockets;

namespace ControlDrawings.Core;

/// <summary>ตรวจว่าเครื่องนี้มองเห็นเซิร์ฟเวอร์ (พอร์ต SMB 445) ก่อนลองใช้รหัสผ่าน</summary>
public sealed class TcpHostProbe(int port = 445, int timeoutMs = 3000) : IHostProbe
{
    public async Task<bool> CanReachAsync(string host, CancellationToken ct)
    {
        using var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try
        {
            await client.ConnectAsync(host, port, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return false;
        }
    }
}
