using System.Text.Json;
using AirPlayServer;

// Prints what the phone does instead of doing it. The tests of the iPhone app
// run against this.
internal sealed class ConsoleHost(string folder) : IPhoneHost
{
    public string UploadFolder => folder;
    public bool RemoteAllowed => true;

    public Task<string?> GetClipboardText()
    {
        Print("get clipboard", "");
        return Task.FromResult<string?>("zażółć from the PC");
    }

    public Task<bool> SetClipboardText(string text)
    {
        Print("set clipboard", text);
        return Task.FromResult(true);
    }

    public Task<bool> OpenLink(Uri link)
    {
        Print("link", link.AbsoluteUri);
        return Task.FromResult(true);
    }

    public void SendInput(IReadOnlyList<PhoneInput> input)
    {
        foreach (PhoneInput item in input)
        {
            Print($"input {item.Type}", item.Type is "move" or "scroll" ? $"{item.X},{item.Y}" : item.Value);
        }
    }

    public void FileReceived(string path) => Print("file", $"{Path.GetFileName(path)} {new FileInfo(path).Length}");

    private static void Print(string action, string value) =>
        Console.WriteLine($"{action}: {JsonSerializer.Serialize(value, Plain)}");

    private static readonly JsonSerializerOptions Plain =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
