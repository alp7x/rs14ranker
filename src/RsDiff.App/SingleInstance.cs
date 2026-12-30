using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace RsDiff.App;

/// <summary>One RS14Ranker window per user (R81). The first run holds a named mutex and listens on a named pipe; a later
/// start sends its files there and ends. If anything about this fails, the app simply starts.</summary>
public static class SingleInstance
{
    private static readonly string Name = "RS14Ranker-" + string.Concat(Environment.UserName.Where(char.IsLetterOrDigit));
    private static Mutex? _mutex;   // held until the process ends
    private static readonly object Gate = new();
    private static Action<string[]>? _received;
    private static readonly List<string[]> Waiting = [];

    /// <summary>True when this run should go on; false when another window took over (and got the files).</summary>
    public static bool TryStart(string[] args)
    {
        try
        {
            _mutex = new Mutex(false, Name);
            bool mine;
            try { mine = _mutex.WaitOne(0); }
            catch (AbandonedMutexException) { mine = true; }   // the last run crashed
            if (mine)
            {
                _ = Task.Run(ServeAsync);
                return true;
            }
            return !HandOver(args);   // the other run doesn't answer (stuck): start anyway
        }
        catch (Exception) { return true; }
    }

    /// <summary>Who gets the files of later starts (none: they only want the window in front). What came in before is
    /// delivered now.</summary>
    public static void Listen(Action<string[]> received)
    {
        List<string[]> early;
        lock (Gate)
        {
            _received = received;
            early = [.. Waiting];
            Waiting.Clear();
        }
        foreach (var paths in early) received(paths);
    }

    private static bool HandOver(string[] args)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(5000);
            // Windows only lets the program in front pass that on.
            if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(-1);
            var paths = args.Select(a => { try { return Path.GetFullPath(a); } catch (Exception) { return a; } }).ToArray();
            var data = JsonSerializer.SerializeToUtf8Bytes(paths);
            pipe.Write(BitConverter.GetBytes(data.Length));
            pipe.Write(data);
            pipe.Flush();
            return Task.Run(pipe.ReadByte).Wait(5000);   // the other run has it
        }
        catch (Exception) { return false; }
    }

    private static async Task ServeAsync()
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync();
                using var limit = new CancellationTokenSource(5000);
                var size = new byte[4];
                await pipe.ReadExactlyAsync(size, limit.Token);
                int length = BitConverter.ToInt32(size);
                if (length is < 0 or > 1_000_000) continue;
                var data = new byte[length];
                await pipe.ReadExactlyAsync(data, limit.Token);
                var paths = JsonSerializer.Deserialize<string[]>(data) ?? [];
                await pipe.WriteAsync(new byte[] { 1 }, limit.Token);
                Action<string[]>? to;
                lock (Gate)
                {
                    to = _received;
                    if (to is null) Waiting.Add(paths);
                }
                to?.Invoke(paths);
            }
            catch (Exception) { await Task.Delay(200); }
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
