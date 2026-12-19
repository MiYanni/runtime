using System.Runtime.InteropServices;
using System.Text;

// Mirrors SetOut.SetOutForwardingToPreviousOut_ConcurrentOutputDoesNotDeadlock from dotnet/runtime#139532.
// The result is written to a file and the process exits through _exit, because once the deadlock occurs
// any managed console write or normal shutdown can block on the same locks.
string mode = args[0];
string resultPath = args[1];

TextWriter originalOut = Console.Out;
Console.SetOut(new ForwardingTextWriter(originalOut));
TextWriter redirectedOut = Console.Out;

using var redirectedOutLocked = new ManualResetEventSlim();
using var originalOutLocked = new ManualResetEventSlim();

var redirectedOutThread = new Thread(() =>
{
    lock (redirectedOut)
    {
        redirectedOutLocked.Set();
        originalOutLocked.Wait();

        redirectedOut.WriteLine("Written through the redirected writer.");
    }
}) { IsBackground = true };

var originalOutThread = new Thread(() =>
{
    redirectedOutLocked.Wait();

    lock (originalOut)
    {
        originalOutLocked.Set();

        if (mode == "resetcolor")
        {
            Console.ResetColor();
        }
        else
        {
            originalOut.WriteLine("Written through the original writer.");
        }
    }
}) { IsBackground = true };

redirectedOutThread.Start();
originalOutThread.Start();

bool completed = redirectedOutThread.Join(TimeSpan.FromSeconds(30)) && originalOutThread.Join(TimeSpan.FromSeconds(30));

File.WriteAllText(resultPath,
    $"mode={mode} result={(completed ? "completed" : "DEADLOCKED (both threads still blocked after 30 s)")} " +
    $"runtime=\"{RuntimeInformation.FrameworkDescription}\" os=\"{RuntimeInformation.OSDescription}\" arch={RuntimeInformation.ProcessArchitecture}\n");

Native.Exit(completed ? 0 : 42);

static class Native
{
    [DllImport("libc", EntryPoint = "_exit")]
    public static extern void Exit(int status);
}

sealed class ForwardingTextWriter(TextWriter writer) : TextWriter
{
    public override Encoding Encoding => writer.Encoding;

    public override void Write(char value) => writer.Write(value);

    public override void Write(string? value) => writer.Write(value);

    public override void WriteLine(string? value) => writer.WriteLine(value);
}
