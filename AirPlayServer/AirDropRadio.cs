using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AirPlayServer;

// State is off, starting, on or error; Detail says why.
internal sealed record AirDropRadioState(string State, string Mode, string EffectiveMode, string Detail);

// The connection to NekoDropService, which drives the Wi-Fi card for AirDrop.
// It is kept open and made again whenever the service comes back.
internal sealed class AirDropRadio : IDisposable
{
    // The card serves only AirDrop. For PCs that are online by cable.
    public const string Dedicated = "dedicated";
    // The card also joins the Wi-Fi network, through the service.
    public const string Concurrent = "concurrent";
    public const string Off = "off";

    private const string PipeName = "nekodrop";
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PauseTimeout = TimeSpan.FromSeconds(2);

    private readonly Action<AirDropRadioState?> report;
    private readonly CancellationTokenSource stop = new();
    private readonly object sync = new();
    private NamedPipeClientStream? pipe;
    private string mode;
    private TaskCompletionSource? paused;

    // report is called on other threads, with null while there is no service.
    public AirDropRadio(string mode, Action<AirDropRadioState?> report)
    {
        this.mode = mode;
        this.report = report;
        _ = Task.Run(Run);
    }

    public void SetMode(string value)
    {
        lock (sync)
        {
            if (mode == value)
            {
                return;
            }
            mode = value;
        }
        Send(new { @do = "mode", mode = value });
    }

    // Gives the Wi-Fi card back to Windows until this app runs again. Waits
    // for the service to hear of it, but not for the card.
    public void Pause()
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (sync)
        {
            if (pipe == null)
            {
                return;
            }
            paused = done;
        }
        Send(new { @do = "client-quit" });
        done.Task.Wait(PauseTimeout);
    }

    public void Dispose()
    {
        stop.Cancel();
    }

    internal static AirDropRadioState? Parse(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            string Text(string name) =>
                root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
            return Text("event") == "state" ? new AirDropRadioState(Text("radio"), Text("mode"), Text("effectiveMode"), Text("detail")) : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private async Task Run()
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using NamedPipeClientStream client = new(".", PipeName, PipeDirection.InOut,
                    PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
                await client.ConnectAsync(RetryDelay, stop.Token);
                if (IsFromSystem(client))
                {
                    await Talk(client);
                }
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or
                OperationCanceledException or ObjectDisposedException)
            {
                // Not installed, stopped, or restarting.
            }
            if (!stop.IsCancellationRequested)
            {
                report(null);
                await Task.Delay(RetryDelay);
            }
        }
    }

    private async Task Talk(NamedPipeClientStream client)
    {
        lock (sync)
        {
            pipe = client;
        }
        try
        {
            // Ends a pause from the last time the app was quit.
            Send(new { @do = "client-open" });
            bool modeSent = false;
            using StreamReader reader = new(client, Encoding.UTF8, false, 4096, leaveOpen: true);
            while (await reader.ReadLineAsync(stop.Token) is string line)
            {
                if (line.Contains("\"client-quit\"", StringComparison.Ordinal))
                {
                    paused?.TrySetResult();
                }
                if (Parse(line) is not AirDropRadioState state)
                {
                    continue;
                }
                string wanted;
                lock (sync)
                {
                    wanted = mode;
                }
                if (!modeSent && state.Mode != wanted)
                {
                    Send(new { @do = "mode", mode = wanted });
                }
                modeSent = true;
                report(state);
            }
        }
        finally
        {
            lock (sync)
            {
                pipe = null;
            }
        }
    }

    // Any program could open a pipe of this name while the service is stopped.
    private static bool IsFromSystem(NamedPipeClientStream client) =>
        client.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner &&
        (owner.IsWellKnown(WellKnownSidType.LocalSystemSid) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));

    private void Send(object command)
    {
        byte[] line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(command) + "\n");
        lock (sync)
        {
            try
            {
                pipe?.Write(line);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // Run connects again.
            }
        }
    }
}
