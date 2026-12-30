using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace AirPlayServer;

internal abstract record AirDropEvent;

// Whether devices can see and reach this PC.
internal sealed record AirDropReceiving(bool On) : AirDropEvent;

// Somebody wants to send something and waits for an answer. Account names the
// sender's Apple ID, but only if Apple's certificate for it was checked; the
// name and the model are whatever the sender says.
internal sealed record AirDropOffer(string Id, string Sender, IReadOnlyList<string> Files, IReadOnlyList<Uri> Links,
    long? Total, string? Account) : AirDropEvent
{
    public string Summary
    {
        get
        {
            string what = (Files.Count, Links.Count) switch
            {
                (0, 0) => "Something",
                (0, 1) => Links[0].AbsoluteUri,
                (0, _) => $"{Links.Count} links",
                (1, _) => Files[0],
                _ => $"{Files[0]} and {Files.Count - 1} more",
            };
            return Total is long bytes ? $"{what} ({AirDropEngine.FormatSize(bytes)})" : what;
        }
    }
}

// The offer was accepted, declined, or is no longer waiting.
internal sealed record AirDropAnswered(string Id, bool Accepted) : AirDropEvent;
internal sealed record AirDropProgress(string Id, long Done, long? Total) : AirDropEvent;
internal sealed record AirDropStored(string Id, string Folder, IReadOnlyList<string> Names) : AirDropEvent;
internal sealed record AirDropLost(string Id, string Reason) : AirDropEvent;
internal sealed record AirDropPeer(string Id, string Name) : AirDropEvent;
internal sealed record AirDropPeerGone(string Id) : AirDropEvent;
// State is asking, sending, finishing, sent, failed, declined, refused or cancelled.
internal sealed record AirDropSend(string Id, string State, long Done, long Total, string Reason) : AirDropEvent;

// Runs NekoDrop's AirDrop engine and talks to it: one JSON object a line, in
// both directions. It is a separate program under the GPL-2.0 that is started
// where it is installed; nothing of it is part of this app.
internal sealed class AirDropEngine : IDisposable
{
    private const int MaxNameLength = 63;
    private static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(3);

    private readonly Process process;
    private readonly Action<AirDropEvent> report;
    private readonly object writeLock = new();
    private bool disposed;

    // report is called on other threads, one call at a time. Throws
    // Win32Exception if the program does not start.
    public AirDropEngine(string program, IEnumerable<string> arguments, string serviceId, Action<AirDropEvent> report)
    {
        this.report = report;
        ProcessStartInfo info = new(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(program) ?? "",
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        info.Environment["NEKODROP_SERVICE_ID"] = serviceId;
        process = Process.Start(info) ?? throw new Win32Exception();
        // Its log; left unread, a full pipe would stop it.
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        Finished = Task.Run(ReadEvents);
    }

    // Ends when the engine does, for whatever reason.
    public Task Finished { get; }

    // The engine always asks. Who is accepted without a question is decided
    // here, where the Apple ID is known.
    public static string[] Arguments(string name, string folder) =>
        ["airdrop", "--name", CleanName(name), "--outdir", folder];

    internal static string CleanName(string name)
    {
        string clean = new([.. name.Where(c => !char.IsControl(c) && !Path.GetInvalidFileNameChars().Contains(c))]);
        clean = clean.Length > MaxNameLength ? clean[..MaxNameLength] : clean;
        clean = clean.Trim().TrimStart('-');
        return clean.Length > 0 ? clean : "PC";
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1000 => $"{bytes} bytes",
        < 1_000_000 => $"{bytes / 1e3:0} KB",
        < 1_000_000_000 => $"{bytes / 1e6:0.#} MB",
        _ => $"{bytes / 1e9:0.##} GB",
    };

    public void Look(bool on) => Write(new JsonObject { ["do"] = "look", ["on"] = on });

    public void Answer(string offer, bool accept) =>
        Write(new JsonObject { ["do"] = "answer", ["id"] = offer, ["accept"] = accept });

    // An offer that was accepted, or something being sent.
    public void Cancel(string id) => Write(new JsonObject { ["do"] = "cancel", ["id"] = id });

    public void Send(string id, string peer, IEnumerable<string> files) => Write(new JsonObject
    {
        ["do"] = "send",
        ["id"] = id,
        ["peer"] = peer,
        ["files"] = new JsonArray([.. files.Select(f => (JsonNode)f)]),
    });

    // For the offers and transfers that follow.
    public void Configure(string name, string folder) => Write(new JsonObject
    {
        ["do"] = "set",
        ["name"] = CleanName(name),
        ["folder"] = folder,
        ["ask"] = true,
    });

    // The engine leaves the network in order when it is asked to, or when its
    // input ends, which also happens if this app crashes.
    public void Dispose()
    {
        lock (writeLock)
        {
            if (disposed)
            {
                return;
            }
        }
        Write(new JsonObject { ["do"] = "quit" });
        lock (writeLock)
        {
            disposed = true;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await process.WaitForExitAsync().WaitAsync(QuitTimeout);
            }
            catch (TimeoutException)
            {
                process.Kill();
            }
            await Finished;
            process.Dispose();
        });
    }

    private void Write(JsonObject command)
    {
        lock (writeLock)
        {
            if (disposed)
            {
                return;
            }
            try
            {
                process.StandardInput.WriteLine(command.ToJsonString());
                process.StandardInput.Flush();
            }
            catch (IOException)
            {
                // It ended; Finished says so.
            }
        }
    }

    private async Task ReadEvents()
    {
        while (await process.StandardOutput.ReadLineAsync() is string line)
        {
            if (Parse(line) is AirDropEvent parsed)
            {
                report(parsed);
            }
        }
    }

    // Null for anything this app has no use for, now or in later versions.
    internal static AirDropEvent? Parse(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            string id = Text(root, "id");
            switch (Text(root, "event"))
            {
                case "receiving":
                    return new AirDropReceiving(root.GetProperty("on").GetBoolean());
                case "asked":
                    string sender = Text(root, "sender");
                    string account = Text(root, "account");
                    return new AirDropOffer(id, sender.Length > 0 ? sender : "An Apple device",
                        [.. Items(root, "files").Select(f => Text(f, "name"))],
                        [.. Items(root, "urls").Select(WebLink).OfType<Uri>()],
                        Number(root, "total"), account.Length > 0 ? account : null);
                case "answered":
                    return new AirDropAnswered(id, Text(root, "how") == "accepted");
                case "incoming":
                    return new AirDropProgress(id, Number(root, "done") ?? 0, Number(root, "total"));
                case "stored":
                    return new AirDropStored(id, Text(root, "folder"),
                        [.. Items(root, "names").Select(n => n.GetString() ?? "")]);
                case "lost":
                    return new AirDropLost(id, Text(root, "reason"));
                case "peer":
                    string name = Text(root, "name");
                    return new AirDropPeer(id, name.Length > 0 ? name : "Apple device");
                case "peer_gone":
                    return new AirDropPeerGone(id);
                case "send":
                    return new AirDropSend(id, Text(root, "state"), Number(root, "done") ?? 0,
                        Number(root, "total") ?? 0, Text(root, "reason"));
                default:
                    return null;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    // Anything else could start a program when it is opened.
    private static Uri? WebLink(JsonElement item) =>
        Uri.TryCreate(item.GetString(), UriKind.Absolute, out Uri? link) &&
        (link.Scheme == Uri.UriSchemeHttp || link.Scheme == Uri.UriSchemeHttps) ? link : null;

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static long? Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out long number) ? number : null;

    private static IEnumerable<JsonElement> Items(JsonElement item, string name) =>
        item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];
}
