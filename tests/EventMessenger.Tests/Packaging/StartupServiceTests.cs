using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using EventMessenger.Service;
using Xunit;

namespace EventMessenger.Tests.Packaging
{
    [Collection("LogWriter")]
    public class StartupServiceTests
    {
        /// <summary>Windows' startup task, as far as the rules go: the user and the policy can have the last word.</summary>
        private sealed class FakeStartupTask : IStartupTaskApi
        {
            public StartupState State;
            public readonly List<string> Calls = new List<string>();
            public Exception FailGet;
            public Exception FailEnable;

            public Task<StartupState> GetStateAsync()
            {
                if (FailGet != null)
                    throw FailGet;

                return Task.FromResult(State);
            }

            public Task<StartupState> RequestEnableAsync()
            {
                Calls.Add("enable");

                if (FailEnable != null)
                    throw FailEnable;

                // what Windows does: the user's "off" in Settings stays off
                if (State == StartupState.Disabled)
                    State = StartupState.Enabled;

                return Task.FromResult(State);
            }

            public Task DisableAsync()
            {
                Calls.Add("disable");
                State = StartupState.Disabled;
                return Task.CompletedTask;
            }
        }

        [Fact]
        public async Task A_plain_exe_has_no_startup_task()
        {
            var service = new StartupService();         // the tests do not run from a package

            Assert.False(service.IsAvailable);
            Assert.Equal(StartupState.NotPackaged, await service.GetStateAsync());
            Assert.Equal(StartupState.NotPackaged, await service.SetEnabledAsync(true));
            Assert.False(StartupService.StartedByStartupTask());
        }

        [Fact]
        public async Task Switching_on_asks_windows_and_reports_the_new_state()
        {
            var api = new FakeStartupTask { State = StartupState.Disabled };
            var service = new StartupService(api);

            Assert.True(service.IsAvailable);
            Assert.Equal(StartupState.Enabled, await service.SetEnabledAsync(true));
            Assert.Equal(new[] { "enable" }, api.Calls);
        }

        [Fact]
        public async Task Switching_off_disables_the_task()
        {
            var api = new FakeStartupTask { State = StartupState.Enabled };

            Assert.Equal(StartupState.Disabled, await new StartupService(api).SetEnabledAsync(false));
            Assert.Equal(new[] { "disable" }, api.Calls);
        }

        [Theory]
        [InlineData(StartupState.Enabled, true)]
        [InlineData(StartupState.Disabled, false)]
        public async Task Nothing_is_asked_of_windows_when_the_task_already_is_as_wanted(StartupState state, bool enable)
        {
            var api = new FakeStartupTask { State = state };

            Assert.Equal(state, await new StartupService(api).SetEnabledAsync(enable));
            Assert.Empty(api.Calls);
        }

        [Theory]
        [InlineData(StartupState.DisabledByUser, true)]
        [InlineData(StartupState.DisabledByPolicy, true)]
        [InlineData(StartupState.EnabledByPolicy, false)]
        public async Task The_decision_of_the_user_or_the_organization_is_not_overridden(StartupState state, bool enable)
        {
            var api = new FakeStartupTask { State = state };

            Assert.Equal(state, await new StartupService(api).SetEnabledAsync(enable));
            Assert.Empty(api.Calls);
        }

        [Fact]
        public async Task A_task_that_windows_does_not_know_is_unknown_and_not_an_error()
        {
            var service = new StartupService(new FakeStartupTask { FailGet = new InvalidOperationException("no such task") });

            Assert.Equal(StartupState.Unknown, await service.GetStateAsync());
            Assert.Equal(StartupState.Unknown, await service.SetEnabledAsync(true));
        }

        [Fact]
        public async Task When_windows_refuses_the_request_the_state_that_remains_is_reported()
        {
            var api = new FakeStartupTask { State = StartupState.Disabled, FailEnable = new InvalidOperationException("refused") };

            Assert.Equal(StartupState.Disabled, await new StartupService(api).SetEnabledAsync(true));
        }

        [Theory]
        [InlineData(StartupState.Enabled, true, true)]
        [InlineData(StartupState.EnabledByPolicy, true, false)]
        [InlineData(StartupState.Disabled, false, true)]
        [InlineData(StartupState.DisabledByUser, false, false)]
        [InlineData(StartupState.DisabledByPolicy, false, false)]
        [InlineData(StartupState.Unknown, false, false)]
        [InlineData(StartupState.NotPackaged, false, false)]
        public void The_menu_item_follows_the_state(StartupState state, bool isOn, bool canChange)
        {
            Assert.Equal(isOn, StartupService.IsOn(state));
            Assert.Equal(canChange, StartupService.CanChange(state));
        }
    }
}
