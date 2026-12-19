using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using EventMessenger.Connector;
using EventMessenger.Tests.Core;
using Xunit;

namespace EventMessenger.Tests.Connector
{
    public class ConnectorInstallerTests : IDisposable
    {
        private readonly TempDirectory dir = new TempDirectory();

        public void Dispose() => dir.Dispose();

        // The "programs" are small text files: "ours:1.2.0.0" is a connector of this program in that version, anything else is somebody
        // else's event_cmd.exe. The version reader is replaced accordingly.
        private static ConnectorFileInfo Read(string path)
        {
            var text = File.ReadAllText(path);
            return text.StartsWith("ours:") ? new ConnectorFileInfo(Version.Parse(text.Substring(5)), true) : new ConnectorFileInfo(new Version(9, 9), false);
        }

        private string Source => dir.File(@"package\event_cmd.exe");

        private string LsmFolder => dir.File(@"ProgramData\SimonsVoss\LockSysMgr\config");

        private void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        private ConnectorInstaller Installer(string packaged = "ours:2.0.0.0", bool lsmInstalled = true, Action<string> log = null)
        {
            if (packaged != null)
                Write(Source, packaged);

            if (lsmInstalled)
                Directory.CreateDirectory(LsmFolder);

            return new ConnectorInstaller(Source, LsmFolder, Read, log);
        }

        private string Target => Path.Combine(LsmFolder, "event_cmd.exe");

        // ------------------------------------------------------------------ status

        [Fact]
        public void Without_the_connector_of_this_program_or_without_lsm_there_is_nothing_to_do()
        {
            Assert.Equal(ConnectorState.SourceMissing, Installer(packaged: null).GetStatus().State);

            var noLsm = new ConnectorInstaller(Source, dir.File("nowhere"), Read);
            Write(Source, "ours:2.0.0.0");
            Assert.Equal(ConnectorState.FolderMissing, noLsm.GetStatus().State);
            Assert.False(noLsm.GetStatus().CanInstall);
        }

        [Theory]
        [InlineData(null, ConnectorState.NotInstalled, true, false)]
        [InlineData("ours:1.0.0.0", ConnectorState.Outdated, true, true)]
        [InlineData("ours:2.0.0.0", ConnectorState.Current, false, true)]
        [InlineData("ours:3.0.0.0", ConnectorState.Newer, false, true)]
        [InlineData("the old event_cmd of the previous program", ConnectorState.Foreign, true, true)]
        public void The_status_says_what_is_in_the_folder_and_what_may_be_done(string installed, ConnectorState expected, bool canInstall, bool canRemove)
        {
            var installer = Installer();
            if (installed != null)
                Write(Target, installed);

            var status = installer.GetStatus();

            Assert.Equal(expected, status.State);
            Assert.Equal((canInstall, canRemove), (status.CanInstall, status.CanRemove));
        }

        [Fact]
        public void The_connector_leaves_a_file_when_it_could_not_deliver_and_the_status_shows_when()
        {
            var installer = Installer();
            Assert.Null(installer.GetStatus().LastUndelivered);

            Write(Path.Combine(LsmFolder, "event_cmd_exe.txt"), "2026-12-19 10:00:00  EventMessenger is not running  1;9;...");

            Assert.NotNull(installer.GetStatus().LastUndelivered);
        }

        // ------------------------------------------------------------------ install

        [Fact]
        public void Installing_copies_the_connector_and_the_status_becomes_current()
        {
            var installer = Installer();

            var result = installer.Install();

            Assert.True(result.Success);
            Assert.Equal(File.ReadAllBytes(Source), File.ReadAllBytes(Target));
            Assert.Equal(ConnectorState.Current, installer.GetStatus().State);
            Assert.Equal(new[] { "event_cmd.exe" }, Directory.GetFiles(LsmFolder).Select(Path.GetFileName));      // no leftovers
        }

        [Fact]
        public void The_folder_of_lsm_is_never_created()
        {
            var installer = Installer(lsmInstalled: false);

            var result = installer.Install();

            Assert.False(result.Success);
            Assert.Equal(ConnectorFailure.FolderMissing, result.Failure);
            Assert.False(Directory.Exists(LsmFolder));
            Assert.False(Directory.Exists(Path.GetDirectoryName(LsmFolder)));
        }

        [Fact]
        public void An_outdated_connector_is_replaced_and_installing_again_changes_nothing_harmful()
        {
            var installer = Installer();
            Write(Target, "ours:1.0.0.0");

            Assert.True(installer.Install().Success);
            Assert.Equal("ours:2.0.0.0", File.ReadAllText(Target));
            Assert.True(installer.Install().Success);
            Assert.Equal("ours:2.0.0.0", File.ReadAllText(Target));
            Assert.Single(Directory.GetFiles(LsmFolder));
        }

        [Fact]
        public void A_connector_that_is_really_running_is_replaced_all_the_same()
        {
            // a running program can be renamed but neither overwritten nor deleted: the helper program, renamed to event_cmd.exe, runs for a while
            var installer = new ConnectorInstaller(Source, LsmFolder, path => path == Source ? new ConnectorFileInfo(new Version(2, 0), true) : new ConnectorFileInfo(new Version(1, 0), true));
            Write(Source, "the new connector");
            Directory.CreateDirectory(LsmFolder);

            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "EchoArgs")))
                File.Copy(file, Path.Combine(LsmFolder, Path.GetFileName(file) == "EchoArgs.exe" ? "event_cmd.exe" : Path.GetFileName(file)));

            using var running = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Target, new[] { dir.File("out.txt"), "sleep:30" })
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            })!;

            try
            {
                System.Threading.Thread.Sleep(500);          // let it start
                Assert.False(running.HasExited);
                Assert.ThrowsAny<IOException>(() => File.Copy(Source, Target, overwrite: true));      // this is why a plain copy would not do
                Assert.ThrowsAny<UnauthorizedAccessException>(() => File.Delete(Target));

                var result = installer.Install();

                Assert.True(result.Success, result.Message);
                Assert.Equal("the new connector", File.ReadAllText(Target));
                Assert.Single(Directory.GetFiles(LsmFolder, "event_cmd.exe.old-*"));                  // the running one waits under another name
            }
            finally
            {
                running.Kill(entireProcessTree: true);
                running.WaitForExit();
            }

            // the next clean-up (the next install or remove) deletes it
            Assert.True(installer.Install().Success);
            Assert.Empty(Directory.GetFiles(LsmFolder, "event_cmd.exe.old-*"));
        }

        [Fact]
        public void A_file_that_somebody_holds_open_is_replaced_too()
        {
            var installer = Installer();
            Write(Target, "ours:1.0.0.0");

            using (new FileStream(Target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                Assert.Throws<IOException>(() => File.Copy(Source, Target, overwrite: true));

                var result = installer.Install();

                Assert.True(result.Success, result.Message);
                Assert.Equal("ours:2.0.0.0", File.ReadAllText(Target));
            }
        }

        [Fact]
        public void An_event_cmd_that_is_not_ours_is_kept_once_and_comes_back_when_the_connector_is_removed()
        {
            var installer = Installer();
            Write(Target, "the old event_cmd of the previous program");

            Assert.True(installer.Install().Success);
            Assert.Equal("the old event_cmd of the previous program", File.ReadAllText(Target + ".original"));
            Assert.Equal(ConnectorState.Current, installer.GetStatus().State);

            // an update later must not replace the kept original with the connector
            Write(Source, "ours:3.0.0.0");
            Assert.True(installer.Install().Success);
            Assert.Equal("the old event_cmd of the previous program", File.ReadAllText(Target + ".original"));

            var removed = installer.Remove();
            Assert.True(removed.Success);
            Assert.Equal(ConnectorOutcome.OriginalRestored, removed.Outcome);
            Assert.Equal("the old event_cmd of the previous program", File.ReadAllText(Target));
            Assert.False(File.Exists(Target + ".original"));
        }

        [Fact]
        public void Without_write_access_to_the_folder_nothing_is_damaged_and_the_reason_is_clear()
        {
            var installer = Installer();
            Write(Target, "ours:1.0.0.0");
            var info = new DirectoryInfo(LsmFolder);
            var me = WindowsIdentity.GetCurrent().User!;
            var deny = new FileSystemAccessRule(me, FileSystemRights.CreateFiles | FileSystemRights.WriteData, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny);

            var security = info.GetAccessControl();
            security.AddAccessRule(deny);
            info.SetAccessControl(security);

            try
            {
                var result = installer.Install();

                Assert.False(result.Success);
                Assert.Equal(ConnectorFailure.AccessDenied, result.Failure);
                Assert.Contains("administrator", result.Message);
                Assert.Equal("ours:1.0.0.0", File.ReadAllText(Target));                  // the connector that was there is still there
            }
            finally
            {
                security = info.GetAccessControl();
                security.RemoveAccessRule(deny);
                info.SetAccessControl(security);
            }
        }

        // ------------------------------------------------------------------ remove

        [Fact]
        public void Removing_takes_the_connector_away_and_leaves_the_log_of_undelivered_events_alone()
        {
            var installer = Installer();
            installer.Install();
            Write(Path.Combine(LsmFolder, "event_cmd_exe.txt"), "a line");

            var result = installer.Remove();

            Assert.True(result.Success);
            Assert.Equal(ConnectorState.NotInstalled, installer.GetStatus().State);
            Assert.Equal(new[] { "event_cmd_exe.txt" }, Directory.GetFiles(LsmFolder).Select(Path.GetFileName));
        }

        [Fact]
        public void A_running_connector_can_be_removed_too_and_a_foreign_one_is_not_touched()
        {
            var installer = Installer();
            installer.Install();

            using (new FileStream(Target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                Assert.True(installer.Remove().Success);

            Assert.False(File.Exists(Target));

            Write(Target, "somebody else's program");
            var result = installer.Remove();
            Assert.True(result.Success);
            Assert.Equal(ConnectorOutcome.ForeignLeftAlone, result.Outcome);
            Assert.Contains("left alone", result.Message);
            Assert.Equal("somebody else's program", File.ReadAllText(Target));
        }

        [Fact]
        public void Removing_without_lsm_fails_cleanly()
        {
            var result = Installer(lsmInstalled: false).Remove();

            Assert.Equal(ConnectorFailure.FolderMissing, result.Failure);
        }

        // ------------------------------------------------------------------ export

        [Fact]
        public void Exporting_copies_the_connector_to_any_folder_and_creates_it()
        {
            var installer = Installer();
            var target = dir.File(@"for the administrator\to copy");

            var result = installer.Export(target);

            Assert.True(result.Success);
            Assert.Equal(Path.Combine(target, "event_cmd.exe"), result.Message);
            Assert.Equal(File.ReadAllBytes(Source), File.ReadAllBytes(result.Message));
        }

        // ------------------------------------------------------------------ the real version resource

        [Fact]
        public void The_version_resource_of_the_built_connector_says_that_it_is_ours_and_which_version()
        {
            var built = FindBuiltConnector();
            if (built == null)
                return;         // the connector is built by tools\build-event-cmd.ps1; the integration tests report the same

            var info = ConnectorInstaller.ReadVersionResource(built);

            Assert.NotNull(info);
            Assert.True(info!.IsOurs);
            Assert.Equal(new Version(1, 0, 0, 0), info.Version);
        }

        [Fact]
        public void Other_programs_are_not_ours_and_a_missing_file_is_nothing()
        {
            var echo = Path.Combine(AppContext.BaseDirectory, "EchoArgs", "EchoArgs.exe");

            Assert.False(ConnectorInstaller.ReadVersionResource(echo)!.IsOurs);
            Assert.Null(ConnectorInstaller.ReadVersionResource(dir.File("missing.exe")));
        }

        private static string FindBuiltConnector()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                var candidate = Path.Combine(d.FullName, "src", "event_cmd", "bin", "Win32", "Release", "event_cmd.exe");

                if (File.Exists(candidate))
                    return candidate;
            }

            return null;
        }
    }
}
