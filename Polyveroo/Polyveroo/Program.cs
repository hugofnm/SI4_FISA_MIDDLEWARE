using System.Diagnostics;
using System.Runtime.InteropServices;

// lance tous les microservices d'un coup

var solutionDir = FindSolutionDir();
if (solutionDir == null)
{
    Console.Error.WriteLine("Polyveroo.slnx introuvable, le launcher doit tourner depuis le repo");
    return 1;
}

// on prend tous les dossiers Polyveroo.XxxService
var serviceDirs = Directory.GetDirectories(solutionDir, "Polyveroo.*Service");
Array.Sort(serviceDirs);
if (serviceDirs.Length == 0)
{
    Console.Error.WriteLine("Aucun service trouvé dans " + solutionDir);
    return 1;
}

var names = new List<string>();
var nameWidth = 0;
for (int i = 0; i < serviceDirs.Length; i++)
{
    var name = Path.GetFileName(serviceDirs[i]).Substring("Polyveroo.".Length);
    names.Add(name);
    if (name.Length > nameWidth)
        nameWidth = name.Length;
}

var dotnetRoot = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", ".."));
var dotnet = Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
var dotnetFound = File.Exists(dotnet);
if (!dotnetFound)
    dotnet = "dotnet";

var colors = new ConsoleColor[]
{
    ConsoleColor.Cyan, ConsoleColor.Green, ConsoleColor.Yellow, ConsoleColor.Magenta,
    ConsoleColor.Blue, ConsoleColor.DarkCyan, ConsoleColor.DarkYellow
};
var consoleLock = new object();
var processes = new List<Process>();
var stop = new ManualResetEventSlim(false);
var running = serviceDirs.Length;

using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { ctx.Cancel = true; stop.Set(); });
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; stop.Set(); });

Console.WriteLine("Lancement de " + serviceDirs.Length + " services : " + string.Join(", ", names));
Console.WriteLine("Ctrl+C pour tout arrêter");
Console.WriteLine();

for (int i = 0; i < serviceDirs.Length; i++)
{
    var name = names[i];
    var color = colors[i % colors.Length];

    var startInfo = new ProcessStartInfo(dotnet);
    startInfo.ArgumentList.Add("run");
    startInfo.ArgumentList.Add("--no-build");
    startInfo.WorkingDirectory = serviceDirs[i];
    startInfo.UseShellExecute = false;
    startInfo.RedirectStandardOutput = true;
    startInfo.RedirectStandardError = true;
    if (dotnetFound && !startInfo.Environment.ContainsKey("DOTNET_ROOT"))
        startInfo.Environment["DOTNET_ROOT"] = dotnetRoot;

    var process = new Process();
    process.StartInfo = startInfo;
    process.EnableRaisingEvents = true;
    process.OutputDataReceived += (_, e) =>
    {
        if (e.Data != null)
            Print(name, color, e.Data);
    };
    process.ErrorDataReceived += (_, e) =>
    {
        if (e.Data != null)
            Print(name, color, e.Data);
    };
    process.Exited += (_, _) =>
    {
        Print(name, color, "-> arrêté (code " + process.ExitCode + ")");
        if (Interlocked.Decrement(ref running) == 0)
            stop.Set();
    };

    process.Start();
    process.BeginOutputReadLine();
    process.BeginErrorReadLine();
    processes.Add(process);
}

stop.Wait();

Console.WriteLine();
Console.WriteLine("Arrêt des services...");
for (int i = 0; i < processes.Count; i++)
{
    try
    {
        if (!processes[i].HasExited)
            processes[i].Kill(true);
        processes[i].WaitForExit(5000);
    }
    catch (InvalidOperationException)
    {
        // déjà arrêté entre temps
    }
}

return 0;

void Print(string name, ConsoleColor color, string line)
{
    lock (consoleLock)
    {
        Console.ForegroundColor = color;
        Console.Write("[" + name.PadRight(nameWidth) + "] ");
        Console.ResetColor();
        Console.WriteLine(line);
    }
}

static string? FindSolutionDir()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Polyveroo.slnx")))
            return dir.FullName;
        dir = dir.Parent;
    }
    return null;
}
