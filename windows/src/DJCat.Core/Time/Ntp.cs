using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace DJCat.Core.Time;

public sealed class NtpException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>计数器读数为 <paramref name="Timestamp"/> 的那一刻，标准时间是 <paramref name="Time"/>；<paramref name="RoundTrip"/> 是一来一回在路上花的时间。</summary>
public sealed record NtpAnswer(DateTimeOffset Time, long Timestamp, TimeSpan RoundTrip);

/// <summary>向时间服务器问标准时间，只收发 NTP。</summary>
public static class Ntp
{
    private static readonly DateTimeOffset Epoch = new(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>在后台问，不卡界面。</summary>
    public static Task<NtpAnswer> AskAsync(string host) => Task.Run(() => Ask(host, TimeProvider.System));

    /// <summary>问几次，取一来一回最快的那次：路上越快，“往返各占一半”的估计越准。</summary>
    public static NtpAnswer Ask(string host, TimeProvider time, int port = 123, int samples = 4, int timeout = 2000)
    {
        if (host.Length == 0) throw new NtpException("没有填写时间服务器");
        IPAddress[] addresses;
        try { addresses = Dns.GetHostAddresses(host); }
        catch (Exception e) when (e is SocketException or ArgumentException) { throw new NtpException($"找不到 {host}", e); }
        // 不少教室网络没有 IPv6，有 IPv4 地址就先用它。
        var server = new IPEndPoint(addresses.OrderBy(a => a.AddressFamily != AddressFamily.InterNetwork).First(), port);

        using var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        NtpAnswer? best = null;
        NtpException? failure = null;
        for (var i = 0; i < samples; i++)
        {
            try
            {
                var answer = AskOnce(socket, server, host, time, timeout);
                if (best is null || answer.RoundTrip < best.RoundTrip) best = answer;
            }
            catch (NtpException e) { failure = e; }
        }
        return best ?? throw failure!;
    }

    private static NtpAnswer AskOnce(Socket socket, IPEndPoint server, string host, TimeProvider time, int timeout)
    {
        var request = new byte[48];
        request[0] = 4 << 3 | 3; // 版本 4，客户端
        // 发送时间填随机数（RFC 9109）：服务器原样抄回，用来认出这一问的回答。
        var token = request.AsSpan(40);
        RandomNumberGenerator.Fill(token);

        var reply = new byte[512];
        var sent = time.GetTimestamp();
        try
        {
            socket.SendTo(request, server);
            // 别处发来的包不算数，也不能让它们一个接一个地把等待拖长。
            var waited = Stopwatch.StartNew();
            int length;
            do
            {
                socket.ReceiveTimeout = Math.Max(1, timeout - (int)waited.ElapsedMilliseconds);
                length = socket.Receive(reply);
            } while (length < 48 || !reply.AsSpan(24, 8).SequenceEqual(token));
        }
        catch (SocketException e) { throw new NtpException($"连不上 {host}", e); }
        var received = time.GetTimestamp();

        var (leap, mode, stratum) = (reply[0] >> 6, reply[0] & 7, reply[1]);
        if (mode != 4 || !reply.AsSpan(40, 8).ContainsAnyExcept((byte)0)) throw new NtpException($"{host} 的回应无效");
        if (leap == 3 || stratum is < 1 or > 15) throw new NtpException($"{host} 自己还没有对准标准时间");

        var (serverReceived, serverSent) = (ReadTime(reply.AsSpan(32)), ReadTime(reply.AsSpan(40)));
        var roundTrip = time.GetElapsedTime(sent, received) - (serverSent - serverReceived);
        if (roundTrip < TimeSpan.Zero) roundTrip = TimeSpan.Zero;
        return new(serverSent + roundTrip / 2, received, roundTrip);
    }

    private static DateTimeOffset ReadTime(ReadOnlySpan<byte> field)
    {
        long seconds = BinaryPrimitives.ReadUInt32BigEndian(field);
        if (seconds < 0x80000000) seconds += 1L << 32; // 2036 年 2 月起 NTP 的秒数从 0 重新数
        var fraction = (long)BinaryPrimitives.ReadUInt32BigEndian(field[4..]) * TimeSpan.TicksPerSecond >> 32;
        return Epoch.AddTicks(seconds * TimeSpan.TicksPerSecond + fraction);
    }
}
