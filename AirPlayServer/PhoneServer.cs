using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AirPlayServer;

// One action of the phone's remote control.
internal readonly record struct PhoneInput(string Type, string Value = "", int X = 0, int Y = 0);

// What the phone can do with this PC. Called on thread pool threads.
internal interface IPhoneHost
{
    string UploadFolder { get; }
    bool RemoteAllowed { get; }
    // Null if there is no text, or it is marked as private.
    Task<string?> GetClipboardText();
    Task<bool> SetClipboardText(string text);
    Task<bool> OpenLink(Uri link);
    void SendInput(IReadOnlyList<PhoneInput> input);
    void FileReceived(string path);
}

// A small HTTP server for the phone's browser and its Shortcuts app.
//
// It only answers devices of the local network, and apart from the empty page
// only those that know the key. The key is in the part of the link after #,
// which browsers do not send; the page passes it on in a header, which other
// websites cannot do. The connection is not encrypted: a phone does not accept
// a certificate made by this PC.
internal sealed class PhoneServer : IDisposable
{
    public const string KeyHeader = "X-Key";

    private const int MaxConnections = 32;
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxTextBytes = 1024 * 1024;
    private const int MaxInputEvents = 500;
    private const int MaxNameLength = 120;
    private const int MaxExtensionLength = 16;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);

    private readonly IPhoneHost host;
    private readonly Func<string> getKey;
    private readonly byte[] page;
    private readonly TcpListener listener;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim slots = new(MaxConnections);

    // getKey is asked for every request, so a new key counts at once. Throws
    // SocketException if the port is taken.
    public PhoneServer(IPhoneHost host, Func<string> getKey, byte[] page, int port)
    {
        this.host = host;
        this.getKey = getKey;
        this.page = page;
        listener = new TcpListener(IPAddress.Any, port) { ExclusiveAddressUse = true };
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = AcceptConnections();
    }

    public int Port { get; }

    public static string CreateKey() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool IsKey(string key) => key.Length == 22 &&
        key.AsSpan().IndexOfAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_") < 0;

    // Ends all connections, also uploads that are running.
    public void Dispose()
    {
        stop.Cancel();
        listener.Stop();
    }

    internal static bool IsLocal(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }
        byte[] b = address.GetAddressBytes();
        return b[0] is 10 or 127 || b[0] == 172 && b[1] is >= 16 and < 32 ||
            b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254;
    }

    // A name that stays in its folder and that Windows accepts.
    internal static string CleanFileName(string name, string contentType)
    {
        StringBuilder clean = new();
        foreach (char c in name[(name.LastIndexOfAny(['/', '\\']) + 1)..])
        {
            // Formatting characters can make a name read differently.
            if (Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0 && !char.IsControl(c) &&
                char.GetUnicodeCategory(c) != UnicodeCategory.Format)
            {
                clean.Append(c);
            }
        }
        string result = clean.ToString().Trim().TrimEnd('.', ' ');
        string extension = Path.GetExtension(result);
        if (extension.Length > MaxExtensionLength)
        {
            // A dot in a long title.
            extension = "";
        }
        string stem = result[..^extension.Length].TrimEnd('.', ' ');
        if (stem.Length == 0)
        {
            // Shortcuts sends files without a name.
            stem = $"iPhone {DateTime.Now:yyyy-MM-dd HHmmss}";
        }
        if (extension.Length == 0)
        {
            extension = contentType.Split(';')[0].Trim().ToLowerInvariant() switch
            {
                "image/jpeg" => ".jpg",
                "image/png" => ".png",
                "image/gif" => ".gif",
                "image/heic" => ".heic",
                "image/webp" => ".webp",
                "video/quicktime" => ".mov",
                "video/mp4" => ".mp4",
                "audio/mpeg" => ".mp3",
                "audio/mp4" or "audio/x-m4a" => ".m4a",
                "application/pdf" => ".pdf",
                "application/zip" => ".zip",
                "text/plain" => ".txt",
                _ => "",
            };
        }
        // Devices such as CON exist in every folder, with any extension.
        string device = stem.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (device is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            device.Length == 4 && (device.StartsWith("COM", StringComparison.Ordinal) ||
                device.StartsWith("LPT", StringComparison.Ordinal)) && !char.IsAsciiLetter(device[3]))
        {
            stem = "_" + stem;
        }
        if (stem.Length > MaxNameLength)
        {
            int length = char.IsHighSurrogate(stem[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
            stem = stem[..length].TrimEnd('.', ' ');
        }
        return stem + extension;
    }

    private async Task AcceptConnections()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);
            }
            catch (SocketException) when (!stop.IsCancellationRequested)
            {
                // That one connection failed before it was accepted.
                continue;
            }
            catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or SocketException)
            {
                return;
            }
            if (client.Client.RemoteEndPoint is not IPEndPoint remote || !IsLocal(remote.Address) || !slots.Wait(0))
            {
                client.Dispose();
                continue;
            }
            _ = Task.Run(() => Serve(client));
        }
    }

    private async Task Serve(TcpClient client)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                Connection connection = new(client.GetStream(), stop.Token);
                bool close = false;
                while (!close)
                {
                    Response response;
                    bool headerOnly = false;
                    try
                    {
                        if (await connection.ReadRequest().ConfigureAwait(false) is not Request request)
                        {
                            return;
                        }
                        headerOnly = request.Method == "HEAD";
                        try
                        {
                            response = await Answer(request).ConfigureAwait(false);
                        }
                        catch (RequestException e)
                        {
                            response = Response.Error(e.Status, e.Message);
                        }
                        // What is left of a body would be taken for the next request.
                        close = request.Close || !request.Body.AtEnd;
                    }
                    catch (RequestException e)
                    {
                        response = Response.Error(e.Status, e.Message);
                        close = true;
                    }
                    await connection.Write(response, headerOnly, close).ConfigureAwait(false);
                }
                await connection.Finish(client.Client).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The phone went away, or the server stops.
        }
        finally
        {
            slots.Release();
        }
    }

    private async Task<Response> Answer(Request request)
    {
        if (request.Path == "/" && request.Method is "GET" or "HEAD")
        {
            return new Response(200, "text/html; charset=utf-8", page);
        }
        if (!request.Path.StartsWith("/api/", StringComparison.Ordinal))
        {
            return Response.Error(404, "Not found");
        }
        // A comparison that takes as long for any wrong key.
        if (!CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(request.Headers.GetValueOrDefault(KeyHeader, "")), Encoding.UTF8.GetBytes(getKey())))
        {
            return Response.Error(401, "Wrong key");
        }

        switch (request.Method, request.Path)
        {
            case ("GET", "/api/status"):
                return Response.Json(new() { ["name"] = Environment.MachineName, ["remote"] = host.RemoteAllowed });

            case ("GET", "/api/clipboard"):
                string text = await host.GetClipboardText().ConfigureAwait(false) ?? "";
                return new Response(200, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

            case ("POST", "/api/clipboard"):
                string copied = await ReadText(request, "text").ConfigureAwait(false);
                return await host.SetClipboardText(copied).ConfigureAwait(false)
                    ? Response.Done : Response.Error(503, "Another program is using the clipboard");

            case ("POST", "/api/link"):
                string address = (await ReadText(request, "url").ConfigureAwait(false)).Trim();
                // Anything else could start programs.
                if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? link) ||
                    link.Scheme != Uri.UriSchemeHttp && link.Scheme != Uri.UriSchemeHttps)
                {
                    return Response.Error(400, "Only web links can be opened");
                }
                return await host.OpenLink(link).ConfigureAwait(false)
                    ? Response.Done : Response.Error(500, "The link could not be opened");

            case ("POST", "/api/upload"):
                return await Upload(request).ConfigureAwait(false);

            case ("POST", "/api/input"):
                if (!host.RemoteAllowed)
                {
                    return Response.Error(403, "Remote control is turned off");
                }
                host.SendInput(ParseInput(await request.Body.ReadAll(MaxTextBytes).ConfigureAwait(false)));
                return Response.Done;

            default:
                return Response.Error(404, "Not found");
        }
    }

    // The body itself, or one field of a JSON body as Shortcuts sends it.
    private static async Task<string> ReadText(Request request, string field)
    {
        byte[] body = await request.Body.ReadAll(MaxTextBytes).ConfigureAwait(false);
        if (!request.ContentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
        {
            return Encoding.UTF8.GetString(body);
        }
        try
        {
            using JsonDocument json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind == JsonValueKind.Object &&
                json.RootElement.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString()!;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
        }
        throw new RequestException(400, $"Expected a text field named {field}");
    }

    private static List<PhoneInput> ParseInput(byte[] body)
    {
        try
        {
            List<PhoneInput> result = [];
            using JsonDocument json = JsonDocument.Parse(body);
            foreach (JsonElement item in json.RootElement.EnumerateArray())
            {
                if (result.Count == MaxInputEvents)
                {
                    break;
                }
                result.Add(new PhoneInput(
                    item.GetProperty("t").GetString() ?? "",
                    item.TryGetProperty("v", out JsonElement value) ? value.GetString() ?? "" : "",
                    item.TryGetProperty("x", out JsonElement x) ? Distance(x) : 0,
                    item.TryGetProperty("y", out JsonElement y) ? Distance(y) : 0));
            }
            return result;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new RequestException(400, "Invalid input");
        }
    }

    private static int Distance(JsonElement value) => (int)Math.Clamp(value.GetDouble(), -5000, 5000);

    private async Task<Response> Upload(Request request)
    {
        string name = CleanFileName(request.Query.GetValueOrDefault("name", ""), request.ContentType);
        string folder = host.UploadFolder;
        string temporary = Path.Combine(folder, $".{Guid.NewGuid():N}.part");
        try
        {
            Directory.CreateDirectory(folder);
            string path;
            try
            {
                using (FileStream file = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, true))
                {
                    byte[] buffer = new byte[256 * 1024];
                    int read;
                    while ((read = await ReadUpload(request.Body, buffer).ConfigureAwait(false)) > 0)
                    {
                        await file.WriteAsync(buffer.AsMemory(0, read), stop.Token).ConfigureAwait(false);
                    }
                }
                path = MoveToFreeName(temporary, folder, name);
            }
            finally
            {
                // Gone already unless something went wrong.
                File.Delete(temporary);
            }
            host.FileReceived(path);
            return Response.Json(new() { ["name"] = Path.GetFileName(path) });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Response.Error(507, "The file could not be saved on the PC");
        }
    }

    // A connection that breaks ends the request. As an IOException it would
    // pass for a full disk.
    private static async Task<int> ReadUpload(Body body, byte[] buffer)
    {
        try
        {
            return await body.Read(buffer).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            throw new OperationCanceledException("The connection broke", e);
        }
    }

    private static string MoveToFreeName(string temporary, string folder, string name)
    {
        for (int i = 1; ; i++)
        {
            string path = Path.Combine(folder, i == 1 ? name
                : $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
            try
            {
                File.Move(temporary, path);
                return path;
            }
            catch (IOException) when (i < 10000 && Path.Exists(path))
            {
            }
        }
    }

    private sealed class RequestException(int status, string message) : Exception(message)
    {
        public int Status => status;
    }

    private sealed record Request(string Method, string Path, Dictionary<string, string> Query,
        Dictionary<string, string> Headers, Body Body, bool Close)
    {
        public string ContentType => Headers.GetValueOrDefault("Content-Type", "");
    }

    private sealed record Response(int Status, string ContentType, byte[] Content)
    {
        public static Response Done => Json(new() { ["ok"] = true });

        public static Response Json(Dictionary<string, object> content, int status = 200) =>
            new(status, "application/json", JsonSerializer.SerializeToUtf8Bytes(content));

        public static Response Error(int status, string message) => Json(new() { ["error"] = message }, status);
    }

    private sealed class Connection(NetworkStream stream, CancellationToken stop)
    {
        private readonly byte[] buffer = new byte[MaxHeaderBytes];
        private int start;
        private int end;

        // Null when the phone closed the connection.
        public async Task<Request?> ReadRequest()
        {
            buffer.AsSpan(start, end - start).CopyTo(buffer);
            end -= start;
            start = 0;
            int length;
            while ((length = buffer.AsSpan(0, end).IndexOf("\r\n\r\n"u8)) < 0)
            {
                if (end == buffer.Length)
                {
                    throw new RequestException(431, "Request too large");
                }
                int read = await ReadStream(buffer.AsMemory(end), end == 0 ? IdleTimeout : ReadTimeout).ConfigureAwait(false);
                if (read == 0)
                {
                    return null;
                }
                end += read;
            }
            string[] lines = Encoding.Latin1.GetString(buffer, 0, length).Split("\r\n");
            start = length + 4;

            string[] first = lines[0].Split(' ');
            if (first.Length != 3 || !first[1].StartsWith('/') || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            {
                throw new RequestException(400, "Invalid request");
            }
            Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines.AsSpan(1))
            {
                // None of the headers used here may come twice, and of the
                // others it does not matter which one counts.
                int colon = line.IndexOf(':');
                if (colon <= 0 || !headers.TryAdd(line[..colon], line[(colon + 1)..].Trim()) &&
                    line[..colon].ToLowerInvariant() is "content-length" or "transfer-encoding" or "x-key")
                {
                    throw new RequestException(400, "Invalid request");
                }
            }

            string path = first[1];
            Dictionary<string, string> query = [];
            int question = path.IndexOf('?');
            if (question >= 0)
            {
                foreach (string pair in path[(question + 1)..].Split('&'))
                {
                    int equals = pair.IndexOf('=');
                    if (equals > 0)
                    {
                        query[pair[..equals]] = Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' '));
                    }
                }
                path = path[..question];
            }

            long? contentLength = 0;
            if (headers.TryGetValue("Transfer-Encoding", out string? encoding))
            {
                if (!encoding.Equals("chunked", StringComparison.OrdinalIgnoreCase) || headers.ContainsKey("Content-Length"))
                {
                    throw new RequestException(400, "Invalid request");
                }
                contentLength = null;
            }
            else if (headers.TryGetValue("Content-Length", out string? given))
            {
                if (!long.TryParse(given, NumberStyles.None, CultureInfo.InvariantCulture, out long parsed))
                {
                    throw new RequestException(400, "Invalid request");
                }
                contentLength = parsed;
            }
            bool waits = headers.GetValueOrDefault("Expect", "").Equals("100-continue", StringComparison.OrdinalIgnoreCase);
            bool close = first[2] == "HTTP/1.0" ||
                headers.GetValueOrDefault("Connection", "").Equals("close", StringComparison.OrdinalIgnoreCase);
            return new Request(first[0], path, query, headers, new Body(this, contentLength, waits), close);
        }

        // What came along with the header first, then the stream.
        public async Task<int> Read(Memory<byte> target)
        {
            if (start == end)
            {
                return await ReadStream(target, ReadTimeout).ConfigureAwait(false);
            }
            int count = Math.Min(target.Length, end - start);
            buffer.AsMemory(start, count).CopyTo(target);
            start += count;
            return count;
        }

        public Task Continue() => WriteStream("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray());

        public Task Write(Response response, bool headerOnly, bool close)
        {
            string reason = response.Status switch
            {
                200 => "OK",
                400 => "Bad Request",
                401 => "Unauthorized",
                403 => "Forbidden",
                404 => "Not Found",
                413 => "Content Too Large",
                _ => "Error",
            };
            byte[] header = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {response.Status} {reason}\r\n" +
                $"Content-Type: {response.ContentType}\r\n" +
                $"Content-Length: {response.Content.Length}\r\n" +
                "Cache-Control: no-store\r\n" +
                "X-Content-Type-Options: nosniff\r\n" +
                "X-Frame-Options: DENY\r\n" +
                "Referrer-Policy: no-referrer\r\n" +
                "Content-Security-Policy: default-src 'none'; connect-src 'self'; " +
                "script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\r\n" +
                $"Connection: {(close ? "close" : "keep-alive")}\r\n\r\n");
            return WriteStream(headerOnly ? header : [.. header, .. response.Content]);
        }

        // Closing with unread data makes Windows reset the connection, and the
        // phone would lose the answer. So some of it is read first.
        public async Task Finish(Socket socket)
        {
            socket.Shutdown(SocketShutdown.Send);
            byte[] rest = new byte[64 * 1024];
            for (int total = 0, read = 1; read > 0 && total < 16 * MaxTextBytes; total += read)
            {
                read = await ReadStream(rest, TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
        }

        private async Task<int> ReadStream(Memory<byte> target, TimeSpan timeout)
        {
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(timeout);
            return await stream.ReadAsync(target, limit.Token).ConfigureAwait(false);
        }

        private async Task WriteStream(byte[] data)
        {
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(ReadTimeout);
            await stream.WriteAsync(data, limit.Token).ConfigureAwait(false);
        }
    }

    // length is null for a chunked body.
    private sealed class Body(Connection connection, long? length, bool senderWaits)
    {
        private long left = length ?? 0;
        private bool waiting = senderWaits;
        private bool firstChunk = true;

        public bool AtEnd { get; private set; } = length == 0;

        // 0 at the end.
        public async Task<int> Read(Memory<byte> target)
        {
            if (AtEnd)
            {
                return 0;
            }
            if (waiting)
            {
                waiting = false;
                await connection.Continue().ConfigureAwait(false);
            }
            if (left == 0 && !await NextChunk().ConfigureAwait(false))
            {
                AtEnd = true;
                return 0;
            }
            int read = await connection.Read(target[..(int)Math.Min(target.Length, left)]).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("The connection ended early");
            }
            left -= read;
            AtEnd = length != null && left == 0;
            return read;
        }

        public async Task<byte[]> ReadAll(int limit)
        {
            if (length > limit)
            {
                throw new RequestException(413, "Too long");
            }
            using MemoryStream result = new();
            byte[] buffer = new byte[16 * 1024];
            int read;
            while ((read = await Read(buffer).ConfigureAwait(false)) > 0)
            {
                if (result.Length + read > limit)
                {
                    throw new RequestException(413, "Too long");
                }
                result.Write(buffer, 0, read);
            }
            return result.ToArray();
        }

        private async Task<bool> NextChunk()
        {
            if (!firstChunk && (await ReadLine().ConfigureAwait(false)).Length != 0)
            {
                throw new RequestException(400, "Invalid request");
            }
            firstChunk = false;
            string size = (await ReadLine().ConfigureAwait(false)).Split(';')[0].Trim();
            if (!long.TryParse(size, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out left) || left < 0)
            {
                throw new RequestException(400, "Invalid request");
            }
            if (left > 0)
            {
                return true;
            }
            // Trailers, which nobody uses, up to an empty line.
            while ((await ReadLine().ConfigureAwait(false)).Length != 0)
            {
            }
            return false;
        }

        private async Task<string> ReadLine()
        {
            StringBuilder line = new();
            byte[] one = new byte[1];
            while (line.Length < 1024)
            {
                if (await connection.Read(one).ConfigureAwait(false) == 0)
                {
                    throw new IOException("The connection ended early");
                }
                if (one[0] == '\n')
                {
                    return line.ToString().TrimEnd('\r');
                }
                line.Append((char)one[0]);
            }
            throw new RequestException(400, "Invalid request");
        }
    }
}
