using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

// Phase 0 spike (see CLAUDE.md / plan): what can a full-trust packaged app do that the
// EventMessenger Store build needs?
//   probe    : package identity, copy a file into LSM's config folder, write to ProgramData /
//              %LOCALAPPDATA% / a plain folder, report Smart App Control state
//   pipe     : host a named pipe (EA2spike) that an unpackaged process must be able to reach
//   client   : connect to that pipe from an unpackaged process (stand-in for event_cmd.exe)
//   cleanup  : remove everything the probe created outside C:\TEMP\em_spike

internal static class Program
{
    private const string OutDir = @"C:\TEMP\em_spike";
    private const string LsmConfig = @"C:\ProgramData\SimonsVoss\LockSysMgr\config";
    private const string ConnectorName = "em_spike_connector.exe";
    private const string PipeName = "EA2spike";
    private const int AppModelErrorNoPackage = 15700;

    private static readonly StringBuilder Report = new();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, StringBuilder? name);

    private static void Log(string text)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {text}";
        Report.AppendLine(line);
        Console.WriteLine(line);
    }

    private static void Step(string name, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log($"[{name}] FAILED: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static int Main(string[] args)
    {
        Directory.CreateDirectory(OutDir);
        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "probe";
        var exitCode = 0;

        Log($"mode={mode} args=[{string.Join(" | ", args)}] user={Environment.UserName} pid={Environment.ProcessId}");
        Log($"process={Environment.ProcessPath}");

        switch (mode)
        {
            case "probe": Probe(); break;
            case "pipe": exitCode = HostPipe(args.Length > 1 && int.TryParse(args[1], out var s) ? s : 60); break;
            case "client": exitCode = Client(args.Length > 1 ? args[1] : "hello from unpackaged client"); break;
            case "cleanup": Cleanup(); break;
            default: Log("unknown mode"); exitCode = 2; break;
        }

        File.AppendAllText(Path.Combine(OutDir, $"log-{mode}.txt"), Report.ToString());
        return exitCode;
    }

    private static string PackageIdentity()
    {
        var length = 0;
        var rc = GetCurrentPackageFullName(ref length, null);
        if (rc == AppModelErrorNoPackage) return "NONE (unpackaged process)";
        var name = new StringBuilder(length);
        rc = GetCurrentPackageFullName(ref length, name);
        return rc == 0 ? name.ToString() : $"error {rc}";
    }

    private static void Probe()
    {
        Log($"package identity: {PackageIdentity()}");
        Log($"LocalApplicationData reported as: {Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)}");

        Step("copy-connector-into-LSM-config", () =>
        {
            Log($"LSM config folder exists: {Directory.Exists(LsmConfig)}");
            var target = Path.Combine(LsmConfig, ConnectorName);
            File.Copy(Environment.ProcessPath!, target, overwrite: true);
            var info = new FileInfo(target);
            Log($"copied connector -> {target} ({info.Length} bytes, exists={info.Exists})");
        });

        Step("write-ProgramData", () =>
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EventMessengerSpike");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "probe.txt"), $"written by {PackageIdentity()} at {DateTime.Now:O}");
            Log($"wrote {dir}\\probe.txt");
        });

        Step("write-LocalAppData", () =>
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EventMessengerSpike");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "probe.txt"), $"written by {PackageIdentity()} at {DateTime.Now:O}");
            Log($"wrote {dir}\\probe.txt (check from an unpackaged shell whether this exact path exists)");
        });

        Step("write-plain-folder", () =>
        {
            File.WriteAllText(Path.Combine(OutDir, "direct.txt"), "control write outside AppData/ProgramData");
            Log($"wrote {OutDir}\\direct.txt");
        });

        Step("smart-app-control", () =>
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CI\Policy");
            var state = key?.GetValue("VerifiedAndReputablePolicyState");
            Log($"Smart App Control VerifiedAndReputablePolicyState={state ?? "<not present>"} (0=off, 1=enforce, 2=evaluation)");
        });
    }

    private static int HostPipe(int seconds)
    {
        Log($"package identity: {PackageIdentity()}");
        var result = 1;
        Step("pipe-server", () =>
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(
                WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                PipeAccessRights.ReadWrite, AccessControlType.Allow));

            using var server = NamedPipeServerStreamAcl.Create(
                PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);

            Log($"pipe \\\\.\\pipe\\{PipeName} listening for {seconds}s ...");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            server.WaitForConnectionAsync(cts.Token).GetAwaiter().GetResult();

            var buffer = new byte[1024];
            var read = server.Read(buffer, 0, buffer.Length);
            Log($"received {read} bytes: \"{Encoding.UTF8.GetString(buffer, 0, read)}\"");
            server.WriteByte(0x06);
            server.Flush();
            Log("ACK sent");
            result = 0;
        });
        return result;
    }

    private static int Client(string message)
    {
        Log($"package identity: {PackageIdentity()}");
        var result = 1;
        Step("pipe-client", () =>
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
            client.Connect(5000);
            var bytes = Encoding.UTF8.GetBytes(message);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            var ack = client.ReadByte();
            Log($"connected, sent {bytes.Length} bytes, ACK={ack}");
            result = ack == 0x06 ? 0 : 1;
        });
        return result;
    }

    private static void Cleanup()
    {
        Step("cleanup-connector", () =>
        {
            var target = Path.Combine(LsmConfig, ConnectorName);
            if (File.Exists(target)) { File.Delete(target); Log($"deleted {target}"); }
            else Log($"nothing to delete at {target}");
        });
        Step("cleanup-ProgramData", () =>
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EventMessengerSpike");
            if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); Log($"deleted {dir}"); }
        });
        Step("cleanup-LocalAppData", () =>
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EventMessengerSpike");
            if (Directory.Exists(dir)) { Directory.Delete(dir, recursive: true); Log($"deleted {dir}"); }
        });
    }
}
