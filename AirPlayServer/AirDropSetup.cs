using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace AirPlayServer;

internal enum AirDropSetupResult
{
    Installed,
    // The user said no to Windows' question.
    Declined,
}

// Installs NekoDrop (https://github.com/zheznanohana/nekodrop), which has the
// driver, the service and the engine that AirDrop needs. Only the version named
// here is ever run: its checksum is part of this app.
internal static class AirDropSetup
{
    public const string Version = "3.8.6";
    public const string ProjectUrl = "https://github.com/zheznanohana/nekodrop";
    private const string FileName = $"nekodrop-{Version}-setup.exe";
    private const string Url = $"{ProjectUrl}/releases/download/v{Version}/{FileName}";
    private const string Sha256 = "01862e96be78087face4166278e9fc249f2783144d32f9e5c1300fb8aac4997d";
    private const long Size = 25_603_480;
    private const string UninstallKey =
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6C1F2E7A-4B8E-4E57-9C61-5E2B1D0A9F31}_is1";
    private const string ClientName = "nekodrop";
    private const int ErrorCancelled = 1223;
    // The setup starts NekoDrop's own app when it is done.
    private static readonly TimeSpan ClientStartTime = TimeSpan.FromSeconds(5);

    private static readonly HttpClient Http = new();

    private static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nekodrop");

    public static string EnginePath => Path.Combine(Folder, "nekodrop-engine.exe");

    public static bool IsInstalled => File.Exists(EnginePath);

    // The setup leaves this mark if the Wi-Fi card cannot do AirDrop.
    public static bool IsCardUnsupported => File.Exists(Path.Combine(Folder, "lan-share-only"));

    public static bool IsOutdated => System.Version.TryParse(
        Registry.GetValue(UninstallKey, "DisplayVersion", null) as string, out Version? installed) &&
        installed < System.Version.Parse(Version);

    // NekoDrop's own app does the same job. Two of them would show this PC twice.
    public static bool IsClientRunning()
    {
        Process[] clients = Process.GetProcessesByName(ClientName);
        Array.ForEach(clients, c => c.Dispose());
        return clients.Length > 0;
    }

    // Windows asks for administrator rights. progress goes from 0 to 1 during
    // the download. Throws IOException, HttpRequestException or
    // InvalidDataException with the reason if it does not work.
    public static async Task<AirDropSetupResult> InstallAsync(IProgress<double> progress, CancellationToken cancellation)
    {
        string directory = Directory.CreateTempSubdirectory("AirDropSetup-").FullName;
        try
        {
            string path = Path.Combine(directory, FileName);
            await DownloadAsync(path, progress, cancellation);
            // Open until the setup has ended, so that the file which was
            // checked cannot be replaced by another.
            await using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] hash = await SHA256.HashDataAsync(file, cancellation);
            if (!Convert.ToHexStringLower(hash).Equals(Sha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException("The downloaded file is not the expected one.");
            }
            KeepClientFromStarting();
            if (!await RunAsync(path))
            {
                return AirDropSetupResult.Declined;
            }
        }
        finally
        {
            UpdateInstaller.DeleteDirectory(directory);
        }
        await Task.Run(RemoveClient, CancellationToken.None);
        return AirDropSetupResult.Installed;
    }

    private static async Task DownloadAsync(string path, IProgress<double> progress, CancellationToken cancellation)
    {
        using HttpResponseMessage response = await Http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, cancellation);
        response.EnsureSuccessStatusCode();
        await using Stream source = await response.Content.ReadAsStreamAsync(cancellation);
        await using FileStream file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellation)) > 0)
        {
            total += read;
            if (total > Size)
            {
                throw new InvalidDataException("The downloaded file is not the expected one.");
            }
            await file.WriteAsync(buffer.AsMemory(0, read), cancellation);
            progress.Report((double)total / Size);
        }
    }

    // False if the user declined.
    private static async Task<bool> RunAsync(string path)
    {
        ProcessStartInfo info = new(path)
        {
            // Without its optional parts: a desktop icon and access for AI assistants.
            Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LANG=en /TASKS=\"\"",
            UseShellExecute = true,
            Verb = "runas",
        };
        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            return false;
        }
        catch (Win32Exception e)
        {
            throw new IOException(e.Message, e);
        }
        using (process)
        {
            if (process == null)
            {
                throw new IOException("The setup did not start.");
            }
            await process.WaitForExitAsync();
            if (process.ExitCode != 0)
            {
                throw new IOException(ReadSetupError() ?? $"The setup ended with code {process.ExitCode}.");
            }
        }
        return true;
    }

    private static string? ReadSetupError()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "nekodrop", "install-error.txt");
        try
        {
            return File.ReadAllText(path).Trim() is { Length: > 0 } text ? text : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Settings the user has already made there are left alone.
    private static void KeepClientFromStarting()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "nekodrop", "settings.json");
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, """{"StartWithWindows": false}""");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            App.LogError("airdrop", e);
        }
    }

    // This app takes the place of NekoDrop's own, so its icon, its entries in
    // Explorer and its start at sign-in go away. It can still be opened.
    private static void RemoveClient()
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!IsClientRunning() && waited.Elapsed < ClientStartTime)
        {
            Thread.Sleep(200);
        }
        try
        {
            foreach (Process client in Process.GetProcessesByName(ClientName))
            {
                using (client)
                {
                    client.Kill();
                    client.WaitForExit(ClientStartTime);
                }
            }
            using Process? unregister = Process.Start(new ProcessStartInfo(Path.Combine(Folder, "nekodrop.exe"), "--unregister")
            {
                CreateNoWindow = true,
            });
            unregister?.WaitForExit(TimeSpan.FromSeconds(15));
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // Then both are there, and this app waits while the other one runs.
            App.LogError("airdrop", e);
        }
    }
}
