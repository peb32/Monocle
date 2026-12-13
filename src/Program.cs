using System.IO.Pipes;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;

namespace Monocle;

static class Program
{
    static readonly string PipeName = "Monocle-" + Environment.UserName;
    public static Options Options = new();

    [STAThread]
    static int Main(string[] args)
    {
        if (OperatingSystem.IsWindows()) WindowsPlatform.AttachParentConsole();
        try { Options = Options.Parse(args); }
        catch (FormatException e) { Console.Error.WriteLine(e.Message); return 2; }
        if (Options.Help) { Console.WriteLine(Options.Usage); return 0; }
        if (!Options.Background && SendToRunning(args)) return 0;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .With(new MacOSPlatformOptions { ShowInDock = false });

    /// <summary>Hands the arguments to an instance that already waits in the tray.</summary>
    static bool SendToRunning(string[] args)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(200);
            if (OperatingSystem.IsWindows()) WindowsPlatform.LetOthersTakeFocus();
            JsonSerializer.Serialize(pipe, args);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { return false; }
    }

    static NamedPipeServerStream? listening;
    public static void StopListening() => listening?.Dispose();

    public static async Task Listen(Action<Options> received)
    {
        using var pipe = listening = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        while (true)
        {
            await pipe.WaitForConnectionAsync();
            try { received(Options.Parse(await JsonSerializer.DeserializeAsync<string[]>(pipe) ?? [])); }
            catch (Exception e) when (e is JsonException or FormatException or IOException) { } // malformed request
            pipe.Disconnect();
        }
    }
}
