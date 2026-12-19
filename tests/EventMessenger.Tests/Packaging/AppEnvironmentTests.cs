using System;
using System.IO;
using EventMessenger.Service;
using Xunit;

namespace EventMessenger.Tests.Packaging
{
    public class AppEnvironmentTests
    {
        private const string LocalAppData = @"C:\Users\someone\AppData\Local";

        [Fact]
        public void The_tests_do_not_run_from_a_package()
        {
            Assert.False(AppEnvironment.IsPackaged);
            Assert.Null(AppEnvironment.PackageFamilyName);
            Assert.Equal(AppEnvironment.DataFolder, AppEnvironment.DataFolderOnDisk);
        }

        [Fact]
        public void A_plain_exe_sees_the_data_folder_where_it_is()
        {
            var folder = Path.Combine(LocalAppData, "EventMessenger");

            Assert.Equal(folder, AppEnvironment.OnDisk(folder, null, LocalAppData));
        }

        [Fact]
        public void A_packaged_app_writes_into_the_private_store_of_its_package_and_Explorer_has_to_look_there()
        {
            var folder = Path.Combine(LocalAppData, "EventMessenger");

            Assert.Equal(Path.Combine(LocalAppData, "Packages", "EventMessenger.Dev_8wekyb3d8bbwe", "LocalCache", "Local", "EventMessenger"),
                         AppEnvironment.OnDisk(folder, "EventMessenger.Dev_8wekyb3d8bbwe", LocalAppData));
        }

        [Fact]
        public void A_folder_outside_of_LocalAppData_is_not_redirected()
        {
            Assert.Equal(@"D:\somewhere\EventMessenger", AppEnvironment.OnDisk(@"D:\somewhere\EventMessenger", "EventMessenger.Dev_8wekyb3d8bbwe", LocalAppData));
        }

        [Fact]
        public void The_connector_comes_from_the_folder_of_the_program()
        {
            var path = AppEnvironment.ConnectorSourcePath;

            Assert.Equal("event_cmd.exe", Path.GetFileName(path));
            Assert.Equal("Connector", Path.GetFileName(Path.GetDirectoryName(path)));
            Assert.StartsWith(AppContext.BaseDirectory, path);
        }

        [Fact]
        public void The_built_program_carries_the_connector_when_it_was_built()
        {
            string built = null;

            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && built == null; d = d.Parent)
            {
                var candidate = Path.Combine(d.FullName, "src", "event_cmd", "bin", "Win32", "Release", "event_cmd.exe");
                built = File.Exists(candidate) ? candidate : null;
            }

            if (built == null)
                return;         // build it with tools\build-event-cmd.ps1; the project then bundles it

            Assert.True(File.Exists(AppEnvironment.ConnectorSourcePath), "The connector is built but not part of the program's output.");
        }
    }
}
