using System.Diagnostics;
using System.Text;

// EchoArgs <outFile> <mode> [arguments...]
//
// Writes the arguments after <mode>, one per line (UTF-8), to <outFile>, then does what <mode> says:
//   exit:N    ends with exit code N
//   sleep:S   waits S seconds (a program that has to be stopped)
//   child:S   starts a copy of itself that waits S seconds, writes its process id to <outFile>.pid, then waits S seconds itself
//   chatty    writes about 1 MB to standard output and standard error (a program that would block on a full pipe)
//   stdin     reads standard input to its end, then writes "eof" to <outFile>.stdin (a program that needs its input closed)
//   cwd       writes the current directory to <outFile>.cwd

var outFile = args[0];
var mode = args.Length > 1 ? args[1] : "exit:0";
var rest = args.Skip(2).ToArray();

File.WriteAllLines(outFile, rest, new UTF8Encoding(false));
Console.Out.WriteLine("hello from EchoArgs");
Console.Error.WriteLine("a message on standard error");

if (mode.StartsWith("exit:"))
    return int.Parse(mode.Substring(5));

if (mode.StartsWith("sleep:"))
{
    Thread.Sleep(TimeSpan.FromSeconds(double.Parse(mode.Substring(6))));
    return 0;
}

if (mode.StartsWith("child:"))
{
    var seconds = mode.Substring(6);
    var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, new[] { outFile + ".child", "sleep:" + seconds }) { UseShellExecute = false, CreateNoWindow = true })!;
    File.WriteAllText(outFile + ".pid", child.Id.ToString());
    Thread.Sleep(TimeSpan.FromSeconds(double.Parse(seconds)));
    return 0;
}

if (mode == "chatty")
{
    var line = new string('x', 1000);
    for (var i = 0; i < 1000; i++)
    {
        Console.Out.WriteLine(line);
        Console.Error.WriteLine(line);
    }

    return 0;
}

if (mode == "stdin")
{
    Console.In.ReadToEnd();
    File.WriteAllText(outFile + ".stdin", "eof");
    return 0;
}

if (mode == "cwd")
{
    File.WriteAllText(outFile + ".cwd", Directory.GetCurrentDirectory());
    return 0;
}

return 0;
