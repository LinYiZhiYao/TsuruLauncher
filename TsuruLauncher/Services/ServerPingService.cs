using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace TsuruLauncher.Services
{
    public sealed class ServerStatusResult
    {
        public bool Online { get; init; }
        public string Host { get; init; } = string.Empty;
        public int Port { get; init; } = 25565;
        public int OnlinePlayers { get; init; }
        public int MaxPlayers { get; init; }
        public long LatencyMs { get; init; }
        public string VersionName { get; init; } = string.Empty;
        public string Motd { get; init; } = string.Empty;
        public string Error { get; init; } = string.Empty;
    }

    /// <summary>
    /// 轻量原生 Minecraft Server List Ping (SLP) 协议探测（TCP VarInt 握手 + JSON 状态包），零外部依赖。
    /// </summary>
    public static class ServerPingService
    {
        public static (string host, int port) ParseAddress(string raw)
        {
            string trimmed = (raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed)) return (string.Empty, 25565);

            int colon = trimmed.LastIndexOf(':');
            if (colon > 0 && colon + 1 < trimmed.Length && int.TryParse(trimmed[(colon + 1)..], out int p) && p is > 0 and <= 65535)
                return (trimmed[..colon].Trim(), p);

            return (trimmed, 25565);
        }

        public static async Task<ServerStatusResult> PingAsync(string address, int timeoutMs = 4000, CancellationToken ct = default)
        {
            var (host, port) = ParseAddress(address);
            if (string.IsNullOrWhiteSpace(host))
                return new ServerStatusResult { Online = false, Error = "请输入服务器地址" };

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            try
            {
                using var tcp = new TcpClient();
                var sw = Stopwatch.StartNew();
                await tcp.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
                long connectMs = sw.ElapsedMilliseconds;

                using NetworkStream stream = tcp.GetStream();

                // 1) Handshake packet (ID = 0x00, next state = 1 [status])
                using (var hs = new MemoryStream())
                {
                    WriteVarInt(hs, 0x00);        // packet id
                    WriteVarInt(hs, 765);         // protocol version (1.20.4, accepted by all modern & legacy servers for SLP)
                    WriteString(hs, host);
                    hs.WriteByte((byte)((port >> 8) & 0xFF));
                    hs.WriteByte((byte)(port & 0xFF));
                    WriteVarInt(hs, 1);           // next state: Status

                    await SendPacketAsync(stream, hs.ToArray(), cts.Token).ConfigureAwait(false);
                }

                // 2) Status Request packet (ID = 0x00, empty)
                await SendPacketAsync(stream, new byte[] { 0x00 }, cts.Token).ConfigureAwait(false);

                // 3) Status Response packet
                _ = await ReadVarIntAsync(stream, cts.Token).ConfigureAwait(false); // total packet length
                int packetId = await ReadVarIntAsync(stream, cts.Token).ConfigureAwait(false);
                if (packetId != 0x00)
                    return new ServerStatusResult { Online = false, Host = host, Port = port, Error = $"非预期的响应包 0x{packetId:X2}" };

                int jsonLen = await ReadVarIntAsync(stream, cts.Token).ConfigureAwait(false);
                if (jsonLen <= 0 || jsonLen > 256 * 1024)
                    return new ServerStatusResult { Online = false, Host = host, Port = port, Error = "响应长度异常" };

                byte[] jsonBytes = await ReadExactAsync(stream, jsonLen, cts.Token).ConfigureAwait(false);
                string jsonStr = Encoding.UTF8.GetString(jsonBytes);

                // 4) Optional Ping/Pong RTT measurement (fall back to connectMs if server closes early)
                long pingMs = connectMs;
                try
                {
                    long payload = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    using var pingBuf = new MemoryStream();
                    WriteVarInt(pingBuf, 0x01);
                    for (int i = 7; i >= 0; i--) pingBuf.WriteByte((byte)((payload >> (i * 8)) & 0xFF));
                    var rttSw = Stopwatch.StartNew();
                    await SendPacketAsync(stream, pingBuf.ToArray(), cts.Token).ConfigureAwait(false);
                    _ = await ReadVarIntAsync(stream, cts.Token).ConfigureAwait(false);
                    int pongId = await ReadVarIntAsync(stream, cts.Token).ConfigureAwait(false);
                    if (pongId == 0x01)
                    {
                        _ = await ReadExactAsync(stream, 8, cts.Token).ConfigureAwait(false);
                        pingMs = Math.Max(1, rttSw.ElapsedMilliseconds);
                    }
                }
                catch { }

                var obj = JObject.Parse(jsonStr);
                int online = (int?)obj["players"]?["online"] ?? 0;
                int max = (int?)obj["players"]?["max"] ?? 0;
                string version = obj["version"]?["name"]?.ToString() ?? string.Empty;
                string motd = ExtractMotd(obj["description"]);

                return new ServerStatusResult
                {
                    Online = true,
                    Host = host,
                    Port = port,
                    OnlinePlayers = online,
                    MaxPlayers = max,
                    LatencyMs = pingMs,
                    VersionName = StripFormattingCodes(version),
                    Motd = StripFormattingCodes(motd)
                };
            }
            catch (OperationCanceledException)
            {
                return new ServerStatusResult { Online = false, Host = host, Port = port, Error = "连接超时" };
            }
            catch (Exception ex)
            {
                return new ServerStatusResult { Online = false, Host = host, Port = port, Error = ex.Message };
            }
        }

        private static string ExtractMotd(JToken? desc)
        {
            if (desc == null) return string.Empty;
            if (desc.Type == JTokenType.String) return desc.ToString();
            var sb = new StringBuilder();
            CollectText(desc, sb);
            return sb.ToString().Trim();
        }

        private static void CollectText(JToken token, StringBuilder sb)
        {
            if (token.Type == JTokenType.String)
            {
                sb.Append(token.ToString());
                return;
            }
            if (token is JObject o)
            {
                if (o["text"] != null) sb.Append(o["text"]!.ToString());
                if (o["extra"] is JArray arr)
                {
                    foreach (var item in arr) CollectText(item, sb);
                }
            }
            else if (token is JArray arr)
            {
                foreach (var item in arr) CollectText(item, sb);
            }
        }

        private static string StripFormattingCodes(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            string cleaned = Regex.Replace(text, @"§[0-9a-fk-orA-FK-OR]", string.Empty);
            cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
            return cleaned;
        }

        private static async Task SendPacketAsync(NetworkStream stream, byte[] packetData, CancellationToken ct)
        {
            using var framed = new MemoryStream(packetData.Length + 5);
            WriteVarInt(framed, packetData.Length);
            framed.Write(packetData, 0, packetData.Length);
            byte[] buf = framed.ToArray();
            await stream.WriteAsync(buf, 0, buf.Length, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }

        private static void WriteString(Stream s, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            WriteVarInt(s, bytes.Length);
            s.Write(bytes, 0, bytes.Length);
        }

        private static void WriteVarInt(Stream s, int value)
        {
            uint v = (uint)value;
            while ((v & ~0x7Fu) != 0)
            {
                s.WriteByte((byte)((v & 0x7Fu) | 0x80u));
                v >>= 7;
            }
            s.WriteByte((byte)v);
        }

        private static async Task<int> ReadVarIntAsync(NetworkStream stream, CancellationToken ct)
        {
            int numRead = 0;
            int result = 0;
            byte[] b = new byte[1];
            while (true)
            {
                int read = await stream.ReadAsync(b, 0, 1, ct).ConfigureAwait(false);
                if (read == 0) throw new EndOfStreamException();
                int val = b[0] & 0x7F;
                result |= val << (7 * numRead);
                numRead++;
                if (numRead > 5) throw new InvalidDataException("VarInt too big");
                if ((b[0] & 0x80) == 0) break;
            }
            return result;
        }

        private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int length, CancellationToken ct)
        {
            byte[] buffer = new byte[length];
            int offset = 0;
            while (offset < length)
            {
                int read = await stream.ReadAsync(buffer, offset, length - offset, ct).ConfigureAwait(false);
                if (read == 0) throw new EndOfStreamException();
                offset += read;
            }
            return buffer;
        }
    }
}
