using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Xunji.OuterWildsBridge;

// One small, read-only HTTP/1.1 endpoint. Using a loopback socket keeps it independent of
// HTTP.sys URL reservations. The client header limits browser access, not other local apps.
internal sealed class StateServer : IDisposable
{
    private const int Port = 38745;
    private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, Port);
    private volatile Snapshot? latest;
    private volatile bool stopped;

    private sealed class Snapshot
    {
        internal readonly byte[] Body;
        internal readonly long Timestamp;

        internal Snapshot(string json, long timestamp)
        {
            Body = Encoding.UTF8.GetBytes(json);
            Timestamp = timestamp;
        }
    }

    internal StateServer()
    {
        try
        {
            listener.ExclusiveAddressUse = true;
            listener.Start(4);
            new Thread(Serve) { IsBackground = true, Name = "Xunji state" }.Start();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Publish(string json, long timestamp) => latest = new Snapshot(json, timestamp);
    internal void Clear() => latest = null;

    private void Serve()
    {
        while (!stopped)
        {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); }
            catch (Exception) { return; }
            try
            {
                using (client)
                {
                    if (stopped) return;
                    client.ReceiveTimeout = client.SendTimeout = 500;
                    using var stream = client.GetStream();
                    if (!AcceptRequest(stream))
                    {
                        Reply(stream, "403 Forbidden");
                        continue;
                    }
                    var current = latest;
                    long age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (current?.Timestamp ?? 0);
                    if (stopped || current == null || age < 0 || age > 2000)
                        Reply(stream, "503 Service Unavailable");
                    else
                        Reply(stream, "200 OK", current.Body);
                }
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (InvalidOperationException) { } // Client disconnected before GetStream.
        }
    }

    private static bool AcceptRequest(NetworkStream stream)
    {
        // No body, pipelining or keep-alive. Limit both memory and total read time per client.
        var buffer = new byte[4096];
        var timer = Stopwatch.StartNew();
        int count = 0;
        while (count < buffer.Length && timer.ElapsedMilliseconds < 500)
        {
            int read = stream.Read(buffer, count, buffer.Length - count);
            if (read == 0) return false;
            count += read;
            if (count < 4 || buffer[count - 4] != 13 || buffer[count - 3] != 10 ||
                buffer[count - 2] != 13 || buffer[count - 1] != 10) continue;

            string[] lines = Encoding.ASCII.GetString(buffer, 0, count - 4)
                .Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines[0] != "GET /v1/state HTTP/1.1") return false;
            bool host = false, client = false;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                int colon = line.IndexOf(':');
                if (colon <= 0 || line.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) return false;
                string key = line.Substring(0, colon);
                if (key.Trim() != key) return false;
                string value = line.Substring(colon + 1).Trim();
                switch (key.ToLowerInvariant())
                {
                    case "host":
                        if (host || value != "127.0.0.1:38745") return false;
                        host = true;
                        break;
                    case "x-xunji-client":
                        if (client || value != "1") return false;
                        client = true;
                        break;
                    case "origin":
                    case "sec-fetch-site":
                    case "transfer-encoding":
                        return false;
                    case "content-length":
                        if (value != "0") return false;
                        break;
                }
            }
            return host && client;
        }
        return false;
    }

    private static void Reply(NetworkStream stream, string status, byte[]? body = null)
    {
        var length = (body?.Length ?? 0).ToString(CultureInfo.InvariantCulture);
        var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json; charset=utf-8" +
            "\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + length + "\r\n\r\n");
        stream.Write(headers, 0, headers.Length);
        if (body != null) stream.Write(body, 0, body.Length);
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        Clear();
        listener.Stop();
    }
}
