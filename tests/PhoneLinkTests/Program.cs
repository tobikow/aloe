// Checks the server behind Connect iPhone over real connections, and the QR
// codes with a reader of their own. Exits with an error on the first failure.
// With --serve <port> <key> it only runs the server and prints what it receives.

using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using AirPlayServer;

if (args is ["--serve", string port, string givenKey])
{
    string received = Directory.CreateTempSubdirectory("phone-link-").FullName;
    using PhoneServer running = new(new ConsoleHost(received), () => givenKey, "<p>page</p>"u8.ToArray(), int.Parse(port));
    await Task.Delay(Timeout.Infinite);
}

TestErrorCorrection();
TestQrCodes();
TestFileNames();
TestLocalAddresses();
await TestServer();
Console.WriteLine("Phone link tests passed");

static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string text = "", [CallerLineNumber] int line = 0)
{
    if (!condition)
    {
        Console.Error.WriteLine($"Line {line}: check failed: {text}");
        Environment.Exit(1);
    }
}

// The example of a version 1-M code for HELLO WORLD that most descriptions of
// QR codes use.
static void TestErrorCorrection()
{
    byte[] data = [32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17];
    byte[] expected = [196, 35, 39, 119, 235, 215, 231, 226, 93, 23];
    Check(QrCode.AddErrorCorrection(data, 1).SequenceEqual(data.Concat(expected)));
}

static void TestQrCodes()
{
    for (int length = 1; length <= QrCode.MaxBytes; length++)
    {
        string text = string.Concat(Enumerable.Range(0, length).Select(i => (char)('!' + (i * 37 + length) % 90)));
        Check(ReadQrCode(QrCode.Encode(text)) == text);
    }
    Check(ReadQrCode(QrCode.Encode("żółw")) == "żółw");
    try
    {
        QrCode.Encode(new string('a', QrCode.MaxBytes + 1));
        Check(false);
    }
    catch (ArgumentException)
    {
    }
}

static string ReadQrCode(bool[,] code)
{
    int size = code.GetLength(0);
    int version = (size - 17) / 4;
    Check(size == code.GetLength(1) && version is >= 1 and <= 6);

    // The format by the published table for level M, from both places.
    string[] formats = ["101010000010010", "101000100100101", "101111001111100", "101101101001011",
        "100010111111001", "100000011001110", "100111110010111", "100101010100000"];
    (int, int)[] first = [(8, 0), (8, 1), (8, 2), (8, 3), (8, 4), (8, 5), (8, 7), (8, 8),
        (7, 8), (5, 8), (4, 8), (3, 8), (2, 8), (1, 8), (0, 8)];
    (int, int)[] second = [.. Enumerable.Range(1, 7).Select(i => (size - i, 8)),
        .. Enumerable.Range(0, 8).Select(i => (8, size - 8 + i))];
    string format = string.Concat(first.Select(p => code[p.Item1, p.Item2] ? '1' : '0'));
    Check(format == string.Concat(second.Select(p => code[p.Item1, p.Item2] ? '1' : '0')));
    int mask = Array.IndexOf(formats, format);
    Check(mask >= 0);
    Check(code[size - 8, 8]);

    // Finder patterns as they are printed in the standard.
    string[] finder = ["#######", "#     #", "# ### #", "# ### #", "# ### #", "#     #", "#######"];
    foreach ((int top, int left) in new[] { (0, 0), (0, size - 7), (size - 7, 0) })
    {
        for (int i = 0; i < 49; i++)
        {
            Check(code[top + i / 7, left + i % 7] == (finder[i / 7][i % 7] == '#'));
        }
    }

    bool IsFunction(int r, int c) =>
        r <= 8 && c <= 8 || r <= 8 && c >= size - 8 || r >= size - 8 && c <= 8 || r == 6 || c == 6 ||
        version > 1 && Math.Abs(r - (size - 7)) <= 2 && Math.Abs(c - (size - 7)) <= 2;
    Func<int, int, bool>[] masks =
    [
        (i, j) => (i + j) % 2 == 0, (i, _) => i % 2 == 0, (_, j) => j % 3 == 0, (i, j) => (i + j) % 3 == 0,
        (i, j) => (i / 2 + j / 3) % 2 == 0, (i, j) => i * j % 2 + i * j % 3 == 0,
        (i, j) => (i * j % 2 + i * j % 3) % 2 == 0, (i, j) => ((i + j) % 2 + i * j % 3) % 2 == 0,
    ];
    List<bool> bits = [];
    int[] pairs = [.. Enumerable.Range(0, size).Reverse().Where(c => c > 6 ? c % 2 == 0 : c % 2 == 1)];
    for (int p = 0; p < pairs.Length; p++)
    {
        for (int i = 0; i < size; i++)
        {
            int row = p % 2 == 0 ? size - 1 - i : i;
            foreach (int column in new[] { pairs[p], pairs[p] - 1 })
            {
                if (!IsFunction(row, column))
                {
                    bits.Add(code[row, column] ^ masks[mask](row, column));
                }
            }
        }
    }
    byte[] words = [.. bits.Chunk(8).Where(b => b.Length == 8).Select(b => b.Aggregate(0, (v, bit) => v * 2 + (bit ? 1 : 0))).Select(v => (byte)v)];

    // Blocks, data per block and correction per block for 1-M to 6-M.
    (int blocks, int data, int ecc) = new[] { (1, 16, 10), (1, 28, 16), (1, 44, 26), (2, 32, 18), (2, 43, 24), (4, 27, 16) }[version - 1];
    Check(words.Length == blocks * (data + ecc));
    byte[] power = new byte[255];
    for (int i = 0, x = 1; i < 255; i++)
    {
        power[i] = (byte)x;
        x = x * 2 > 255 ? x * 2 ^ 285 : x * 2;
    }
    List<byte> content = [];
    for (int b = 0; b < blocks; b++)
    {
        byte[] block = [.. Enumerable.Range(0, data + ecc).Select(i => words[i * blocks + b])];
        for (int s = 0; s < ecc; s++)
        {
            // A block without errors has the generator's roots.
            int sum = 0;
            for (int i = 0; i < block.Length; i++)
            {
                if (block[i] != 0)
                {
                    sum ^= power[(Array.IndexOf(power, block[i]) + s * (block.Length - 1 - i)) % 255];
                }
            }
            Check(sum == 0);
        }
        content.AddRange(block[..data]);
    }
    Check(content[0] >> 4 == 4);
    int length = (content[0] & 15) << 4 | content[1] >> 4;
    return Encoding.UTF8.GetString([.. Enumerable.Range(1, length).Select(i => (byte)(content[i] << 4 | content[i + 1] >> 4))]);
}

static void TestFileNames()
{
    (string, string, string)[] cases =
    [
        ("IMG_1.HEIC", "image/heic", "IMG_1.HEIC"),
        ("../../evil.txt", "", "evil.txt"),
        (@"C:\Windows\System32\evil.dll", "", "evil.dll"),
        ("a:b.txt", "", "ab.txt"),
        ("photo.jpg:hidden.exe", "", "photo.jpghidden.exe"),
        ("CON", "", "_CON"),
        ("con.txt", "", "_con.txt"),
        ("COM1.log", "", "_COM1.log"),
        ("COM¹", "", "_COM¹"),
        ("common.txt", "", "common.txt"),
        ("name. . .", "", "name"),
        ("gpj.\u202Eexe", "", "gpj.exe"),
        ("zażółć 🐢.png", "", "zażółć 🐢.png"),
        ("picture", "image/jpeg; x=y", "picture.jpg"),
        ("a\r\nb\0.txt", "", "ab.txt"),
    ];
    foreach ((string name, string type, string expected) in cases)
    {
        string result = PhoneServer.CleanFileName(name, type);
        Check(result == expected, $"{name} gives {result}");
    }
    foreach (string name in new[] { "", ".", "..", "/", "...", "\u202E" })
    {
        Check(PhoneServer.CleanFileName(name, "image/png").StartsWith("iPhone 2"));
        Check(PhoneServer.CleanFileName(name, "image/png").EndsWith(".png"));
    }
    Check(PhoneServer.CleanFileName(new string('x', 500) + ".pdf", "") == new string('x', 120) + ".pdf");
}

static void TestLocalAddresses()
{
    foreach (string address in new[] { "127.0.0.1", "10.1.2.3", "172.16.0.1", "172.31.255.255", "192.168.1.7", "169.254.1.1", "::ffff:192.168.1.7" })
    {
        Check(PhoneServer.IsLocal(IPAddress.Parse(address)), address);
    }
    foreach (string address in new[] { "8.8.8.8", "172.15.0.1", "172.32.0.1", "192.169.1.1", "100.64.0.1", "2001:db8::1", "::ffff:8.8.8.8" })
    {
        Check(!PhoneServer.IsLocal(IPAddress.Parse(address)), address);
    }
}

static async Task TestServer()
{
    string folder = Path.Combine(Path.GetTempPath(), $"phone-link-{Guid.NewGuid():N}");
    FakeHost host = new(folder);
    string key = PhoneServer.CreateKey();
    Check(PhoneServer.IsKey(key) && !PhoneServer.IsKey("") && !PhoneServer.IsKey(key + "a") && key != PhoneServer.CreateKey());
    string current = key;
    PhoneServer server = new(host, () => current, "<p>page</p>"u8.ToArray(), 0);
    try
    {
        using HttpClient stranger = new() { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
        using HttpClient phone = new() { BaseAddress = stranger.BaseAddress };
        phone.DefaultRequestHeaders.Add(PhoneServer.KeyHeader, key);

        // Without the key there is only the page.
        Check(await stranger.GetStringAsync("/") == "<p>page</p>");
        foreach (string path in new[] { "status", "clipboard" })
        {
            Check((await stranger.GetAsync($"/api/{path}")).StatusCode == HttpStatusCode.Unauthorized, path);
        }
        foreach (string path in new[] { "clipboard", "link", "upload?name=a.txt", "input" })
        {
            Check((await stranger.PostAsync($"/api/{path}", new StringContent("[]"))).StatusCode == HttpStatusCode.Unauthorized, path);
        }
        Check(host.Calls == 0 && !Directory.Exists(folder));
        Check((await phone.GetAsync("/other")).StatusCode == HttpStatusCode.NotFound);
        Check((await phone.GetAsync("/api/upload")).StatusCode == HttpStatusCode.NotFound);
        HttpResponseMessage page = await phone.GetAsync("/");
        Check(!page.Headers.Contains("Access-Control-Allow-Origin") && page.Headers.Contains("Content-Security-Policy"));

        // Clipboard and links, as the page and as Shortcuts send them.
        Check((await phone.PostAsync("/api/clipboard", new StringContent("zażółć 🐢"))).IsSuccessStatusCode && host.Clipboard == "zażółć 🐢");
        Check(await phone.GetStringAsync("/api/clipboard") == "zażółć 🐢");
        Check((await phone.PostAsJsonAsync("/api/clipboard", new { text = "json" })).IsSuccessStatusCode && host.Clipboard == "json");
        Check((await phone.PostAsJsonAsync("/api/clipboard", new { other = "x" })).StatusCode == HttpStatusCode.BadRequest);
        Check((await phone.PostAsync("/api/clipboard", new ByteArrayContent(new byte[2_000_000]))).StatusCode == HttpStatusCode.RequestEntityTooLarge);
        Check((await phone.PostAsync("/api/link", new StringContent(" https://example.com/a?b=c "))).IsSuccessStatusCode && host.Link == "https://example.com/a?b=c");
        foreach (string link in new[] { "file:///C:/Windows/System32/calc.exe", "calc.exe", @"\\server\share", "javascript:alert(1)", "ms-settings:", "" })
        {
            Check((await phone.PostAsync("/api/link", new StringContent(link))).StatusCode == HttpStatusCode.BadRequest, link);
        }
        Check(host.Link == "https://example.com/a?b=c");

        // The remote control follows its switch at once.
        Check((await phone.PostAsync("/api/input", new StringContent("""[{"t":"move","x":1}]"""))).StatusCode == HttpStatusCode.Forbidden);
        Check(host.Input.Count == 0);
        host.RemoteAllowed = true;
        Check((await phone.PostAsync("/api/input", new StringContent("""[{"t":"move","x":3.7,"y":-1e9},{"t":"text","v":"ż"}]"""))).IsSuccessStatusCode);
        Check(host.Input.SequenceEqual([new PhoneInput("move", "", 3, -5000), new PhoneInput("text", "ż")]));
        foreach (string input in new[] { "", "{}", "[1]", "[{}]", """[{"t":1}]""", """[{"t":"move","x":"a"}]""" })
        {
            Check((await phone.PostAsync("/api/input", new StringContent(input))).StatusCode == HttpStatusCode.BadRequest, input);
        }

        // Files: whole, in chunks, at once, and never over an existing one.
        byte[] content = new byte[5_000_000];
        new Random(1).NextBytes(content);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            using HttpRequestMessage request = new(HttpMethod.Post, "/api/upload?name=" + Uri.EscapeDataString("../zdjęcie 1.jpg"));
            request.Content = new ByteArrayContent(content);
            request.Headers.TransferEncodingChunked = i % 2 == 0;
            request.Headers.ExpectContinue = i % 4 < 2;
            Check((await phone.SendAsync(request)).IsSuccessStatusCode);
        }));
        string[] files = Directory.GetFiles(folder);
        Check(files.Length == 8 && host.Files.Order().SequenceEqual(files.Order()));
        Check(files.All(f => File.ReadAllBytes(f).AsSpan().SequenceEqual(content)));
        Check(files.Select(Path.GetFileName).Contains("zdjęcie 1.jpg") && files.Select(Path.GetFileName).Contains("zdjęcie 1 (8).jpg"));
        Check((await phone.PostAsync("/api/upload?name=empty.txt", new ByteArrayContent([]))).IsSuccessStatusCode);

        // An upload that breaks off leaves nothing behind.
        string head = $"POST /api/upload?name=broken.bin HTTP/1.1\r\nHost: x\r\n{PhoneServer.KeyHeader}: {key}\r\n";
        using (TcpClient broken = new("127.0.0.1", server.Port))
        {
            broken.GetStream().Write(Encoding.ASCII.GetBytes(head + "Content-Length: 1000000\r\n\r\nabc"));
            await Until(() => Directory.GetFiles(folder, "*.part").Length == 1);
        }
        await Until(() => Directory.GetFiles(folder, "*.part").Length == 0);
        Check(Directory.GetFiles(folder).Length == 9);

        // What is not HTTP, or could be read in two ways, is refused.
        foreach (string request in new[]
        {
            "hello\r\n\r\n",
            "GET http://other/ HTTP/1.1\r\n\r\n",
            head + "Content-Length: 3\r\nTransfer-Encoding: chunked\r\n\r\nabc",
            head + "Content-Length: 3\r\nContent-Length: 4\r\n\r\nabcd",
            head + "Content-Length: -1\r\n\r\n",
            head + "Transfer-Encoding: gzip\r\n\r\n",
            head + "Transfer-Encoding: chunked\r\n\r\nxyz\r\n",
        })
        {
            Check((await SendRaw(server.Port, request)).StartsWith("HTTP/1.1 400 "), request);
        }
        Check((await SendRaw(server.Port, "GET / HTTP/1.1\r\nX: " + new string('x', 20_000))).StartsWith("HTTP/1.1 431 "));
        Check(Directory.GetFiles(folder).Length == 9);

        // Two requests that arrive together are both answered.
        string both = await SendRaw(server.Port, "GET / HTTP/1.1\r\n\r\nGET /x HTTP/1.1\r\nConnection: close\r\n\r\n");
        Check(both.StartsWith("HTTP/1.1 200 ") && both.Contains("HTTP/1.1 404 "));

        // Many idle connections neither stop the server nor stay counted.
        List<TcpClient> idle = [.. Enumerable.Range(0, 60).Select(_ => new TcpClient("127.0.0.1", server.Port))];
        idle.ForEach(c => c.Dispose());
        await UntilAsync(async () =>
        {
            try
            {
                return (await stranger.GetAsync("/")).IsSuccessStatusCode;
            }
            catch (HttpRequestException)
            {
                return false;
            }
        });

        // A new key locks the old one out.
        current = PhoneServer.CreateKey();
        Check((await phone.GetAsync("/api/status")).StatusCode == HttpStatusCode.Unauthorized);

        server.Dispose();
        await UntilAsync(async () =>
        {
            try
            {
                using TcpClient late = new();
                await late.ConnectAsync("127.0.0.1", server.Port);
                return false;
            }
            catch (SocketException)
            {
                return true;
            }
        });
    }
    finally
    {
        server.Dispose();
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }
}

static async Task<string> SendRaw(int port, string request)
{
    using TcpClient client = new("127.0.0.1", port);
    NetworkStream stream = client.GetStream();
    stream.ReadTimeout = 10_000;
    await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
    client.Client.Shutdown(SocketShutdown.Send);
    using StreamReader reader = new(stream, Encoding.UTF8);
    return await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
}

static Task Until(Func<bool> condition, [CallerLineNumber] int line = 0) => UntilAsync(() => Task.FromResult(condition()), line);

static async Task UntilAsync(Func<Task<bool>> condition, [CallerLineNumber] int line = 0)
{
    DateTime end = DateTime.UtcNow.AddSeconds(10);
    while (!await condition())
    {
        Check(DateTime.UtcNow < end, "waited too long", line);
        await Task.Delay(20);
    }
}

internal sealed class FakeHost(string folder) : IPhoneHost
{
    private readonly Lock sync = new();

    public string Clipboard = "";
    public string Link = "";
    public List<string> Files = [];
    public List<PhoneInput> Input = [];
    public int Calls;

    public string UploadFolder => folder;
    public bool RemoteAllowed { get; set; }

    public Task<string?> GetClipboardText()
    {
        Calls++;
        return Task.FromResult<string?>(Clipboard);
    }

    public Task<bool> SetClipboardText(string text)
    {
        Calls++;
        Clipboard = text;
        return Task.FromResult(true);
    }

    public Task<bool> OpenLink(Uri link)
    {
        Calls++;
        Link = link.AbsoluteUri;
        return Task.FromResult(true);
    }

    public void SendInput(IReadOnlyList<PhoneInput> input)
    {
        Calls++;
        Input.AddRange(input);
    }

    public void FileReceived(string path)
    {
        lock (sync)
        {
            Calls++;
            Files.Add(path);
        }
    }
}
