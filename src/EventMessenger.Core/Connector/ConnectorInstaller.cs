using System.Diagnostics;
using System.Security.Cryptography;

namespace EventMessenger.Connector
{
    public enum ConnectorState
    {
        /// <summary>the connector that belongs to this program is missing from the program's own files (a build without it)</summary>
        SourceMissing,

        /// <summary>LSM's config folder does not exist: LSM is not installed here, or the folder is somewhere else</summary>
        FolderMissing,

        NotInstalled,

        /// <summary>there is an event_cmd.exe in the folder, but not ours (e.g. the one of the old EventMessenger, or a test program)</summary>
        Foreign,

        /// <summary>ours, but older than the one that comes with this program</summary>
        Outdated,

        Current,

        /// <summary>ours, and newer than the one that comes with this program</summary>
        Newer
    }

    public enum ConnectorFailure
    {
        None,
        SourceMissing,
        FolderMissing,

        /// <summary>the account that runs the program may not write to LSM's folder</summary>
        AccessDenied,

        /// <summary>the file is held open by another program and could not be replaced</summary>
        InUse,

        Other
    }

    /// <summary>What is known about an event_cmd.exe: its file version and whether it is the connector of this program.</summary>
    public sealed record ConnectorFileInfo(Version? Version, bool IsOurs);

    public sealed record ConnectorStatus(ConnectorState State, string TargetFolder, string TargetPath, ConnectorFileInfo? Installed, ConnectorFileInfo? Packaged,
        DateTime? LastUndelivered)
    {
        /// <summary>Whether Install would change something useful.</summary>
        public bool CanInstall => State is ConnectorState.NotInstalled or ConnectorState.Foreign or ConnectorState.Outdated;

        public bool CanRemove => State is ConnectorState.Foreign or ConnectorState.Outdated or ConnectorState.Current or ConnectorState.Newer;
    }

    /// <summary>What a successful install/remove did, for callers that tell the user (the message itself is English, for the log).</summary>
    public enum ConnectorOutcome
    {
        Done,

        /// <summary>Remove: the event_cmd.exe there is not ours and there is no kept original, so nothing was touched</summary>
        ForeignLeftAlone,

        /// <summary>Remove: the event_cmd.exe that was there before the connector was installed is back</summary>
        OriginalRestored
    }

    public sealed record ConnectorResult(bool Success, ConnectorFailure Failure, string Message, ConnectorOutcome Outcome = ConnectorOutcome.Done);

    /// <summary>
    /// Puts the connector <c>event_cmd.exe</c> - the program LSM starts for every event - where LSM finds it
    /// (<c>C:\ProgramData\SimonsVoss\LockSysMgr\config</c>), keeps it current and takes it away again.
    /// </summary>
    /// <remarks>
    /// A Store app cannot install anything outside its package, and uninstalling a package does not remove what the app copied, so
    /// the program does the copy itself, on the user's request, and offers the removal. It never creates LSM's folder, never touches
    /// anything but this one file (and the files it made itself next to it), and replaces the file by renaming: a connector that is
    /// running at that moment (it runs for a fraction of a second per event) cannot be overwritten, but it can be renamed.
    /// </remarks>
    public sealed class ConnectorInstaller
    {
        public const string FileName = "event_cmd.exe";

        /// <summary>The file the connector appends to when it could not deliver an event.</summary>
        public const string UndeliveredFileName = "event_cmd_exe.txt";

        private const string PendingSuffix = ".new";
        private const string OldPattern = FileName + ".old-*";
        private const string OriginalSuffix = ".original";

        private readonly string sourcePath;
        private readonly Func<string, ConnectorFileInfo?> read;
        private readonly Action<string>? log;

        /// <summary>LSM's config folder on this computer.</summary>
        public static string DefaultFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SimonsVoss", "LockSysMgr", "config");

        /// <param name="sourcePath">the connector that comes with this program</param>
        /// <param name="targetFolder">the folder LSM runs it from</param>
        /// <param name="readFile">for tests: how the version of a file is read; by default from its version resource</param>
        public ConnectorInstaller(string sourcePath, string targetFolder, Func<string, ConnectorFileInfo?>? readFile = null, Action<string>? log = null)
        {
            this.sourcePath = sourcePath;
            TargetFolder = targetFolder;
            read = readFile ?? ReadVersionResource;
            this.log = log;
        }

        public string TargetFolder { get; }

        /// <summary>The connector that comes with this program.</summary>
        public string SourcePath => sourcePath;

        public string TargetPath => Path.Combine(TargetFolder, FileName);

        /// <summary>The version resource of the exe says whether it is ours (ProductName "EventMessenger") and which version.</summary>
        public static ConnectorFileInfo? ReadVersionResource(string path)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);

                var version = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);
                var ours = string.Equals(info.ProductName, "EventMessenger", StringComparison.Ordinal)
                           && (info.FileDescription ?? "").Contains("connector", StringComparison.OrdinalIgnoreCase);

                return new ConnectorFileInfo(version, ours);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
            {
                return null;
            }
        }

        public ConnectorStatus GetStatus()
        {
            var packaged = File.Exists(sourcePath) ? read(sourcePath) : null;
            var undelivered = LastUndelivered();

            if (packaged == null)
                return new ConnectorStatus(ConnectorState.SourceMissing, TargetFolder, TargetPath, null, null, undelivered);

            if (!Directory.Exists(TargetFolder))
                return new ConnectorStatus(ConnectorState.FolderMissing, TargetFolder, TargetPath, null, packaged, null);

            if (!File.Exists(TargetPath))
                return new ConnectorStatus(ConnectorState.NotInstalled, TargetFolder, TargetPath, null, packaged, undelivered);

            var installed = read(TargetPath);

            ConnectorState state;

            if (installed == null || !installed.IsOurs)
                state = ConnectorState.Foreign;
            else if (installed.Version < packaged.Version)
                state = ConnectorState.Outdated;
            else if (installed.Version > packaged.Version)
                state = ConnectorState.Newer;
            else
                state = ConnectorState.Current;

            return new ConnectorStatus(state, TargetFolder, TargetPath, installed, packaged, undelivered);
        }

        private DateTime? LastUndelivered()
        {
            var path = Path.Combine(TargetFolder, UndeliveredFileName);

            try
            {
                return File.Exists(path) ? File.GetLastWriteTime(path) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        // ------------------------------------------------------------------ install

        /// <summary>
        /// Copies the connector into LSM's folder. A connector that is already there is renamed, not overwritten; one that is not ours
        /// is first kept once as <c>event_cmd.exe.original</c> so that <see cref="Remove"/> can put it back.
        /// </summary>
        public ConnectorResult Install()
        {
            if (!File.Exists(sourcePath))
                return Fail(ConnectorFailure.SourceMissing, "The connector that belongs to this program was not found: " + sourcePath);

            if (!Directory.Exists(TargetFolder))
                return Fail(ConnectorFailure.FolderMissing, "LSM's config folder does not exist (LSM is not installed here, or the folder is elsewhere): " + TargetFolder);

            var pending = TargetPath + PendingSuffix;
            string? renamed = null;

            try
            {
                CleanUp();

                File.Copy(sourcePath, pending, overwrite: true);

                if (File.Exists(TargetPath))
                {
                    var existing = read(TargetPath);
                    var backup = TargetPath + OriginalSuffix;

                    if ((existing == null || !existing.IsOurs) && !File.Exists(backup))
                        File.Copy(TargetPath, backup);

                    renamed = TargetPath + ".old-" + DateTime.UtcNow.Ticks;
                    File.Move(TargetPath, renamed);
                }

                File.Move(pending, TargetPath);

                if (!SameContent(sourcePath, TargetPath))
                    throw new IOException("The copy is not identical to the original.");

                CleanUp();
                log?.Invoke("Connector installed: " + TargetPath);
                return new ConnectorResult(true, ConnectorFailure.None, "The connector was installed.");
            }
            catch (Exception ex)
            {
                TryRestore(renamed);
                TryDelete(pending);
                return Fail(Classify(ex), Describe(ex));
            }
        }

        // ------------------------------------------------------------------ remove

        /// <summary>Takes the connector away (and puts back the one that was there before, if this program kept it).</summary>
        public ConnectorResult Remove()
        {
            if (!Directory.Exists(TargetFolder))
                return Fail(ConnectorFailure.FolderMissing, "LSM's config folder does not exist: " + TargetFolder);

            try
            {
                if (File.Exists(TargetPath))
                {
                    var existing = read(TargetPath);

                    // never remove a program that is not ours without having it back: only what this program installed (or replaced) is its business
                    if ((existing == null || !existing.IsOurs) && !File.Exists(TargetPath + OriginalSuffix))
                        return new ConnectorResult(true, ConnectorFailure.None, "The event_cmd.exe in LSM's folder is not the connector of this program and was left alone.", ConnectorOutcome.ForeignLeftAlone);

                    var aside = TargetPath + ".old-" + DateTime.UtcNow.Ticks;
                    File.Move(TargetPath, aside);          // renaming works while the file is running, deleting does not
                }

                var original = TargetPath + OriginalSuffix;
                var restored = File.Exists(original);

                if (restored)
                {
                    File.Move(original, TargetPath);
                    log?.Invoke("Connector removed; the connector that was there before is back: " + TargetPath);
                }
                else
                {
                    log?.Invoke("Connector removed: " + TargetPath);
                }

                CleanUp();
                return new ConnectorResult(true, ConnectorFailure.None, "The connector was removed.", restored ? ConnectorOutcome.OriginalRestored : ConnectorOutcome.Done);
            }
            catch (Exception ex)
            {
                return Fail(Classify(ex), Describe(ex));
            }
        }

        // ------------------------------------------------------------------ export

        /// <summary>
        /// Copies the connector to a folder of the user's choice (when LSM's folder is not writable for this program, or elsewhere).
        /// </summary>
        public ConnectorResult Export(string folder)
        {
            if (!File.Exists(sourcePath))
                return Fail(ConnectorFailure.SourceMissing, "The connector that belongs to this program was not found: " + sourcePath);

            try
            {
                Directory.CreateDirectory(folder);
                File.Copy(sourcePath, Path.Combine(folder, FileName), overwrite: true);
                return new ConnectorResult(true, ConnectorFailure.None, Path.Combine(folder, FileName));
            }
            catch (Exception ex)
            {
                return Fail(Classify(ex), Describe(ex));
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Deletes the renamed old versions and a leftover half copy, as far as they are not in use any more.</summary>
        private void CleanUp()
        {
            try
            {
                foreach (var file in Directory.GetFiles(TargetFolder, OldPattern))
                    TryDelete(file);

                TryDelete(TargetPath + PendingSuffix);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // best effort
            }
        }

        private void TryRestore(string? renamed)
        {
            if (renamed == null || File.Exists(TargetPath) || !File.Exists(renamed))
                return;

            try
            {
                File.Move(renamed, TargetPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log?.Invoke("The previous connector could not be put back: " + ex.Message);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // still running: the next clean-up gets it
            }
        }

        private static bool SameContent(string a, string b)
        {
            using var first = File.OpenRead(a);
            using var second = File.OpenRead(b);
            return SHA256.HashData(first).AsSpan().SequenceEqual(SHA256.HashData(second));
        }

        private static ConnectorFailure Classify(Exception ex)
        {
            return ex switch
            {
                UnauthorizedAccessException => ConnectorFailure.AccessDenied,
                IOException io when IsSharingViolation(io) => ConnectorFailure.InUse,
                _ => ConnectorFailure.Other
            };
        }

        // ERROR_SHARING_VIOLATION (32) and ERROR_LOCK_VIOLATION (33)
        private static bool IsSharingViolation(IOException ex)
        {
            var code = ex.HResult & 0xFFFF;
            return code == 32 || code == 33;
        }

        private ConnectorResult Fail(ConnectorFailure failure, string message)
        {
            log?.Invoke("Connector: " + message);
            return new ConnectorResult(false, failure, message);
        }

        private static string Describe(Exception ex)
        {
            return ex is UnauthorizedAccessException
                ? "This Windows account may not write to LSM's folder. Use \"Copy to...\" and place the file there as an administrator. (" + ex.Message + ")"
                : ex.Message;
        }
    }
}
