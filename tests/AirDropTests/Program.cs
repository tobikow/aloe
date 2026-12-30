// Checks how the app talks to NekoDrop's AirDrop engine. Without arguments this
// program plays the engine itself, so nothing has to be installed. With the path
// of the real nekodrop-engine.exe it sends files between two of them on this PC,
// without the Wi-Fi card. Exits with an error on the first failure.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using AirPlayServer;

if (args is ["airdrop", ..])
{
    PlayEngine(args);
    return;
}
TestParsing();
TestNames();
await TestFakeEngine();
if (args is [string engine])
{
    await TestRealEngine(engine);
}
Console.WriteLine("AirDrop tests passed");

static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string text = "", [CallerLineNumber] int line = 0)
{
    if (!condition)
    {
        Console.Error.WriteLine($"Line {line}: check failed: {text}");
        Environment.Exit(1);
    }
}

static void TestParsing()
{
    // As the engine writes them.
    Check(AirDropEngine.Parse("""{"event":"receiving","on":true,"port":8771,"reason":null}""") == new AirDropReceiving(true));
    AirDropOffer offer = (AirDropOffer)AirDropEngine.Parse("""
        {"account":"aid:00112233445566778899aabbccddeeff","address":"fe80::1","contact":false,"event":"asked",
         "files":[{"name":"IMG_1.JPG","size":1200000,"type":"public.jpeg"},{"name":"żółw.mov","size":null,"type":"x"}],
         "icon":"","id":"r1","links":0,"model":"iPhone17,1","peer":"fe80::1","sender":"Jan’s iPhone","total":1200000,"urls":[],"waits":true}
        """.ReplaceLineEndings(""))!;
    Check(offer.Id == "r1" && offer.Sender == "Jan’s iPhone" && offer.Account == "aid:00112233445566778899aabbccddeeff");
    Check(offer.Files.SequenceEqual(["IMG_1.JPG", "żółw.mov"]) && offer.Links.Count == 0);
    Check(offer.Summary == "IMG_1.JPG and 1 more (1.2 MB)");

    AirDropOffer links = (AirDropOffer)AirDropEngine.Parse("""
        {"event":"asked","id":"r2","sender":null,"account":null,"files":[],"total":null,
         "urls":["https://example.com/a","file:///C:/Windows/System32/calc.exe","ms-settings:","javascript:alert(1)","nonsense"]}
        """.ReplaceLineEndings(""))!;
    Check(links.Account == null && links.Sender == "An Apple device");
    Check(links.Links.Count == 1 && links.Summary == "https://example.com/a");

    Check(AirDropEngine.Parse("""{"event":"answered","id":"r1","how":"accepted"}""") == new AirDropAnswered("r1", true));
    foreach (string how in new[] { "declined", "expired", "left" })
    {
        Check(AirDropEngine.Parse($$"""{"event":"answered","id":"r1","how":"{{how}}"}""") == new AirDropAnswered("r1", false));
    }
    Check(AirDropEngine.Parse("""{"event":"incoming","id":"r1","done":5,"total":null}""") == new AirDropProgress("r1", 5, null));
    AirDropStored stored = (AirDropStored)AirDropEngine.Parse("""{"event":"stored","id":"r1","folder":"C:\\x","names":["a","b"],"live":[]}""")!;
    Check(stored.Folder == @"C:\x" && stored.Names.SequenceEqual(["a", "b"]));
    Check(AirDropEngine.Parse("""{"event":"lost","id":"r1","reason":"cancelled"}""") == new AirDropLost("r1", "cancelled"));
    Check(AirDropEngine.Parse("""{"event":"peer","id":"p","name":"iPhone","model":null}""") == new AirDropPeer("p", "iPhone"));
    Check(AirDropEngine.Parse("""{"event":"peer_gone","id":"p"}""") == new AirDropPeerGone("p"));
    Check(AirDropEngine.Parse("""{"event":"send","id":"s","state":"failed","reason":"gone","detail":null}""") == new AirDropSend("s", "failed", 0, 0, "gone"));
    foreach (string other in new[] { "", "text", "[]", "1", "null", "{}", """{"event":1}""", """{"event":"receiving"}""",
        """{"event":"receiving","on":"yes"}""", """{"event":"link","up":true}""", """{"event":"stored","id":"r1","names":[1]}""" })
    {
        Check(AirDropEngine.Parse(other) == null, other);
    }

    Check(AirDropRadio.Parse("""{"event":"state","radio":"on","mode":"dedicated","effectiveMode":"dedicated","detail":"","channel":44}""") ==
        new AirDropRadioState("on", "dedicated", "dedicated", ""));
    foreach (string other in new[] { "", "[]", "{}", """{"event":"log"}""" })
    {
        Check(AirDropRadio.Parse(other) == null, other);
    }
}

static void TestNames()
{
    Check(AirDropEngine.CleanName("ALOES") == "ALOES");
    Check(AirDropEngine.CleanName("a/b\\c:\n") == "abc");
    // Must not pass for an option of the engine.
    Check(AirDropEngine.CleanName("--take-all") == "take-all");
    Check(AirDropEngine.CleanName(" // ") == "PC");
    Check(AirDropEngine.CleanName(new string('x', 100)).Length == 63);
    Check(!AirDropEngine.Arguments("x", @"C:\y").Contains("--take-all"));
}

static async Task TestFakeEngine()
{
    BlockingCollection<AirDropEvent> events = [];
    using AirDropEngine engine = new(Environment.ProcessPath!, AirDropEngine.Arguments("Żółw", @"C:\some folder"), "0123456789ab", events.Add);
    AirDropPeer hello = (AirDropPeer)Next(events);
    Check(hello.Id == "0123456789ab" && hello.Name == @"airdrop|--name|Żółw|--outdir|C:\some folder");
    engine.Look(true);
    CheckCommand(events, """{"do":"look","on":true}""");
    engine.Answer("r1", true);
    CheckCommand(events, """{"do":"answer","id":"r1","accept":true}""");
    engine.Send("s1", "p1", [@"C:\żółw ""1"".txt", "b"]);
    CheckCommand(events, """{"do":"send","id":"s1","peer":"p1","files":["C:\\żółw \"1\".txt","b"]}""");
    engine.Cancel("s1");
    CheckCommand(events, """{"do":"cancel","id":"s1"}""");
    engine.Configure("Name", @"D:\x");
    CheckCommand(events, """{"do":"set","name":"Name","folder":"D:\\x","ask":true}""");
    engine.Dispose();
    CheckCommand(events, """{"do":"quit"}""");
    await engine.Finished.WaitAsync(TimeSpan.FromSeconds(10));
    engine.Look(false);

    // One that ends by itself, and one that does not listen.
    using AirDropEngine short_ = new(Environment.ProcessPath!, ["airdrop", "exit"], "", _ => { });
    await short_.Finished.WaitAsync(TimeSpan.FromSeconds(10));
    short_.Look(true);
    AirDropEngine deaf = new(Environment.ProcessPath!, ["airdrop", "deaf"], "", _ => { });
    deaf.Dispose();
    await deaf.Finished.WaitAsync(TimeSpan.FromSeconds(10));
}

static void PlayEngine(string[] args)
{
    if (args is [_, "exit"])
    {
        return;
    }
    if (args is [_, "deaf"])
    {
        Thread.Sleep(Timeout.Infinite);
    }
    Console.InputEncoding = Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    // More than a pipe holds, to see that the log is read.
    Console.Error.Write(new string('x', 200_000));
    Say(Environment.GetEnvironmentVariable("NEKODROP_SERVICE_ID")!, string.Join('|', args));
    while (Console.ReadLine() is string line)
    {
        Say("command", line);
        if (line.Contains("\"quit\""))
        {
            return;
        }
    }

    static void Say(string id, string name) =>
        Console.WriteLine(JsonSerializer.Serialize(new { @event = "peer", id, name }));
}

static AirDropEvent Next(BlockingCollection<AirDropEvent> events, int seconds = 10, [CallerLineNumber] int line = 0)
{
    Check(events.TryTake(out AirDropEvent? next, TimeSpan.FromSeconds(seconds)), "an event in time", line);
    return next!;
}

static void CheckCommand(BlockingCollection<AirDropEvent> events, string expected, [CallerLineNumber] int line = 0)
{
    string given = ((AirDropPeer)Next(events, line: line)).Name;
    using JsonDocument a = JsonDocument.Parse(given);
    using JsonDocument b = JsonDocument.Parse(expected);
    Check(JsonElement.DeepEquals(a.RootElement, b.RootElement), given, line);
}

// Two engines on the loopback address: one that receives as this app does, and
// one that sends to it.
static async Task TestRealEngine(string program)
{
    string root = Directory.CreateTempSubdirectory("airdrop-tests-").FullName;
    string inbox = Directory.CreateDirectory(Path.Combine(root, "in")).FullName;
    string photo = Path.Combine(root, "żółw 1.jpg");
    string large = Path.Combine(root, "large.bin");
    File.WriteAllText(photo, "not really a photo");
    File.WriteAllBytes(large, RandomNumberGenerator.GetBytes(50_000_000));

    BlockingCollection<AirDropEvent> received = [];
    BlockingCollection<AirDropEvent> sent = [];
    string[] keys = ["--keys", Path.Combine(root, "keys"), "--loopback", "--port", "18771"];
    using AirDropEngine receiver = new(program, [.. AirDropEngine.Arguments("Receiver", inbox), .. keys], "0123456789ab", received.Add);
    Check(Until<AirDropReceiving>(received).On);
    using AirDropEngine sender = new(program, ["airdrop", "--name", "Sender", "--outdir", root, "--loopback", "--port", "18772",
        "--keys", Path.Combine(root, "keys2"), "--peer", "[::1]:18771"], "ba9876543210", sent.Add);
    sender.Look(true);
    AirDropPeer peer = Until<AirDropPeer>(sent);
    Check(peer.Name == "Receiver");

    sender.Send("one", peer.Id, [photo, large]);
    AirDropOffer offer = Until<AirDropOffer>(received);
    Check(offer.Sender == "Sender" && offer.Files.Count == 2 && offer.Account == null);
    Check(Directory.GetFiles(inbox).Length == 0);
    receiver.Answer(offer.Id, true);
    AirDropStored stored = Until<AirDropStored>(received, 60);
    Check(stored.Id == offer.Id && stored.Names.Count == 2);
    Check(File.ReadAllBytes(Path.Combine(stored.Folder, "żółw 1.jpg")).SequenceEqual(File.ReadAllBytes(photo)));
    Check(File.ReadAllBytes(Path.Combine(stored.Folder, "large.bin")).SequenceEqual(File.ReadAllBytes(large)));
    Check(UntilEnd(sent) == "sent");

    sender.Send("two", peer.Id, [photo]);
    receiver.Answer(Until<AirDropOffer>(received).Id, false);
    Check(UntilEnd(sent) is "declined" or "refused");
    Check(!Until<AirDropAnswered>(received).Accepted);
    Check(Directory.GetFiles(inbox).Length == 2);

    receiver.Dispose();
    sender.Dispose();
    await Task.WhenAll(receiver.Finished, sender.Finished).WaitAsync(TimeSpan.FromSeconds(10));
    Directory.Delete(root, true);
    Console.WriteLine("Real engine: received, declined and stopped as expected");
}

static T Until<T>(BlockingCollection<AirDropEvent> events, int seconds = 20, [CallerLineNumber] int line = 0) where T : AirDropEvent
{
    DateTime end = DateTime.UtcNow.AddSeconds(seconds);
    while (true)
    {
        if (Next(events, Math.Max(1, (int)(end - DateTime.UtcNow).TotalSeconds), line) is T found &&
            found is not AirDropAnswered { Accepted: true })
        {
            return found;
        }
    }
}

static string UntilEnd(BlockingCollection<AirDropEvent> events)
{
    while (true)
    {
        string state = Until<AirDropSend>(events, 60).State;
        if (state is not ("asking" or "sending" or "finishing"))
        {
            return state;
        }
    }
}
