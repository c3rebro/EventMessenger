using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using EventMessenger.Connector;
using EventMessenger.Service;
using EventMessenger.Tests.Core;
using Xunit;

namespace EventMessenger.Tests.Connector
{
    /// <summary>The rules around the connector: nothing before the user asks, updates only for a connector the user installed.</summary>
    public class ConnectorServiceTests : IDisposable
    {
        private readonly TempDirectory dir = new TempDirectory();

        public void Dispose() => dir.Dispose();

        // the "programs" are text files: "ours:1.2.0.0" is a connector of this program in that version
        private static ConnectorFileInfo Read(string path)
        {
            var text = File.ReadAllText(path);
            return text.StartsWith("ours:") ? new ConnectorFileInfo(Version.Parse(text.Substring(5)), true) : new ConnectorFileInfo(new Version(9, 9), false);
        }

        private string Source => dir.File(@"package\event_cmd.exe");

        private string LsmFolder => dir.File(@"lsm\config");

        private string Target => Path.Combine(LsmFolder, "event_cmd.exe");

        private ConfigService NewConfig() => new ConfigService(dir.File("data"), new FakeProtector());

        private ConnectorService Service(ConfigService config, bool lsmInstalled = true, string packaged = "ours:2.0.0.0")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Source)!);
            File.WriteAllText(Source, packaged);

            if (lsmInstalled)
                Directory.CreateDirectory(LsmFolder);

            return new ConnectorService(config, new ConnectorInstaller(Source, LsmFolder, Read));
        }

        private readonly List<string> started = new List<string>();

        // a service whose "run the connector" test only records what it was asked to start
        private ConnectorService ServiceWithTest(ConfigService config, ConnectorRunResult result, SmartAppControlState sac = SmartAppControlState.Off)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Source)!);
            File.WriteAllText(Source, "ours:2.0.0.0");
            Directory.CreateDirectory(LsmFolder);

            return new ConnectorService(config, new ConnectorInstaller(Source, LsmFolder, Read), () => sac, (path, token) =>
            {
                started.Add(path);
                return Task.FromResult(result);
            });
        }

        private void Put(string text)
        {
            Directory.CreateDirectory(LsmFolder);
            File.WriteAllText(Target, text);
        }

        // ------------------------------------------------------------------ what the user did is remembered

        [Fact]
        public void Installing_is_remembered_and_survives_a_restart()
        {
            var config = NewConfig();
            Assert.False(config.Settings.ConnectorManaged);

            Assert.True(Service(config).Install().Success);

            Assert.True(config.Settings.ConnectorManaged);
            Assert.True(NewConfig().Settings.ConnectorManaged);           // read back from config.json
        }

        [Fact]
        public void A_failed_install_is_not_remembered()
        {
            var config = NewConfig();

            var result = Service(config, lsmInstalled: false).Install();

            Assert.False(result.Success);
            Assert.False(config.Settings.ConnectorManaged);
            Assert.False(Directory.Exists(LsmFolder));
        }

        [Fact]
        public void Removing_is_remembered_so_that_no_update_brings_the_connector_back()
        {
            var config = NewConfig();
            var service = Service(config);
            service.Install();

            Assert.True(service.Remove().Success);

            Assert.False(config.Settings.ConnectorManaged);
            Assert.False(NewConfig().Settings.ConnectorManaged);
            Assert.Null(service.UpdateIfManaged());
            Assert.False(File.Exists(Target));
        }

        // ------------------------------------------------------------------ the update at program start

        [Fact]
        public void An_outdated_connector_the_user_installed_is_updated()
        {
            var config = NewConfig();
            var service = Service(config);
            service.Install();
            File.WriteAllText(Source, "ours:3.0.0.0");                // the program was updated and brings a newer connector

            var result = service.UpdateIfManaged();

            Assert.NotNull(result);
            Assert.True(result!.Success);
            Assert.Equal("ours:3.0.0.0", File.ReadAllText(Target));
        }

        [Theory]
        [InlineData(false, "ours:1.0.0.0")]       // the user never installed it: not ours to touch, however old
        [InlineData(true, "ours:2.0.0.0")]        // current
        [InlineData(true, "ours:3.0.0.0")]        // newer than this program's: never downgrade
        [InlineData(true, "the old event_cmd of the previous program")]       // a foreign file is replaced only when the user says so
        [InlineData(true, null)]                  // the user deleted it by hand: stays deleted
        public void In_every_other_case_the_start_leaves_the_folder_alone(bool managed, string installed)
        {
            var config = NewConfig();
            config.Settings.ConnectorManaged = managed;
            var service = Service(config);

            if (installed != null)
                Put(installed);

            Assert.Null(service.UpdateIfManaged());

            if (installed != null)
                Assert.Equal(installed, File.ReadAllText(Target));
            else
                Assert.False(File.Exists(Target));

            Assert.Empty(Directory.GetFiles(LsmFolder, "*.original"));
        }

        [Fact]
        public void Without_the_packaged_connector_there_is_nothing_to_update_with()
        {
            var config = NewConfig();
            config.Settings.ConnectorManaged = true;
            var service = Service(config);
            Put("ours:1.0.0.0");
            File.Delete(Source);                                      // the packaged connector is gone: nothing to update with

            var result = service.UpdateIfManaged();

            Assert.Null(result);                                      // the status is SourceMissing, not Outdated: nothing to do
            Assert.Equal("ours:1.0.0.0", File.ReadAllText(Target));
        }

        // ------------------------------------------------------------------ the one-time hint

        [Fact]
        public void The_hint_is_due_once_when_lsm_is_there_and_the_connector_is_not()
        {
            var config = NewConfig();
            var service = Service(config);

            Assert.True(service.IsHintDue());

            service.MarkHintShown();

            Assert.False(service.IsHintDue());
            Assert.False(NewConfig().Settings.ConnectorManaged);
            Assert.False(new ConnectorService(NewConfig(), new ConnectorInstaller(Source, LsmFolder, Read)).IsHintDue());        // also after a restart
        }

        [Theory]
        [InlineData("ours:2.0.0.0")]
        [InlineData("ours:1.0.0.0")]
        [InlineData("the old event_cmd of the previous program")]
        public void No_hint_when_there_already_is_an_event_cmd(string installed)
        {
            var service = Service(NewConfig());
            Put(installed);

            Assert.False(service.IsHintDue());
        }

        [Fact]
        public void No_hint_without_lsm_or_without_a_connector_to_install()
        {
            Assert.False(Service(NewConfig(), lsmInstalled: false).IsHintDue());

            var noSource = new ConnectorService(NewConfig(), new ConnectorInstaller(dir.File("nothing.exe"), LsmFolder, Read));
            Directory.CreateDirectory(LsmFolder);
            Assert.False(noSource.IsHintDue());
        }

        // ------------------------------------------------------------------ does Windows let the connector run?

        [Theory]
        [InlineData(null)]                                                        // not installed
        [InlineData("the old event_cmd of the previous program")]                 // somebody else's program: never started
        public async Task Only_the_connector_of_this_program_is_ever_started_for_the_test(string installed)
        {
            var service = ServiceWithTest(NewConfig(), new ConnectorRunResult(ConnectorRunOutcome.Runs, 3, ""));

            if (installed != null)
                Put(installed);

            Assert.Null(await service.CheckRunsAsync());
            Assert.Empty(started);
        }

        [Fact]
        public async Task Without_lsm_there_is_nothing_to_start()
        {
            var service = new ConnectorService(NewConfig(), new ConnectorInstaller(Source, dir.File("nowhere"), Read), () => SmartAppControlState.Off,
                (path, token) => throw new InvalidOperationException("must not start anything"));
            Directory.CreateDirectory(Path.GetDirectoryName(Source)!);
            File.WriteAllText(Source, "ours:2.0.0.0");

            Assert.Null(await service.CheckRunsAsync());
        }

        [Theory]
        [InlineData("ours:1.0.0.0")]
        [InlineData("ours:2.0.0.0")]
        [InlineData("ours:3.0.0.0")]
        public async Task A_connector_of_this_program_is_started_where_lsm_would_start_it(string installed)
        {
            var expected = new ConnectorRunResult(ConnectorRunOutcome.Blocked, null, "blocked");
            var service = ServiceWithTest(NewConfig(), expected);
            Put(installed);

            var result = await service.CheckRunsAsync();

            Assert.Same(expected, result);
            Assert.Equal(new[] { Target }, started);
        }

        [Theory]
        [InlineData(ConnectorRunOutcome.Blocked, SmartAppControlState.Off, true)]                 // a policy
        [InlineData(ConnectorRunOutcome.CouldNotStart, SmartAppControlState.On, true)]            // most likely Smart App Control
        [InlineData(ConnectorRunOutcome.CouldNotStart, SmartAppControlState.Evaluation, true)]
        [InlineData(ConnectorRunOutcome.CouldNotStart, SmartAppControlState.Off, false)]
        [InlineData(ConnectorRunOutcome.CouldNotStart, SmartAppControlState.NotPresent, false)]
        [InlineData(ConnectorRunOutcome.Runs, SmartAppControlState.On, false)]
        [InlineData(ConnectorRunOutcome.UnexpectedExit, SmartAppControlState.On, false)]
        [InlineData(ConnectorRunOutcome.TimedOut, SmartAppControlState.On, false)]
        public void A_failure_looks_like_a_block_when_it_is_one_or_when_smart_app_control_is_the_likely_reason(ConnectorRunOutcome outcome, SmartAppControlState sac, bool blocked)
        {
            Assert.Equal(blocked, ConnectorService.LooksBlocked(new ConnectorRunResult(outcome, null, ""), sac));
        }

        [Fact]
        public void No_result_is_no_block()
        {
            Assert.False(ConnectorService.LooksBlocked(null, SmartAppControlState.On));
        }

        [Fact]
        public void The_hash_for_an_administrator_is_the_sha256_of_the_connector_that_comes_with_the_program()
        {
            var service = Service(NewConfig());

            Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Source))), service.GetConnectorSha256());

            File.Delete(Source);
            Assert.Null(service.GetConnectorSha256());
        }

        [Fact]
        public void The_state_of_smart_app_control_comes_from_the_injected_reader()
        {
            var service = ServiceWithTest(NewConfig(), new ConnectorRunResult(ConnectorRunOutcome.Runs, 3, ""), SmartAppControlState.Evaluation);

            Assert.Equal(SmartAppControlState.Evaluation, service.GetSmartAppControl());
        }

        [Fact]
        public void The_service_works_on_the_connector_that_comes_with_the_program()
        {
            var expected = Path.Combine(AppContext.BaseDirectory, "Connector", "event_cmd.exe");

            Assert.Equal(expected, AppEnvironment.ConnectorSourcePath);
            Assert.Equal(ConnectorInstaller.DefaultFolder, new ConnectorService(NewConfig()).TargetFolder);
        }
    }
}
