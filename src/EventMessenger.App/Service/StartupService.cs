using System;
using System.Threading.Tasks;

using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;

namespace EventMessenger.Service
{
	public enum StartupState
	{
		/// <summary>not started from a package (a plain exe): Windows offers no startup task, nothing to switch</summary>
		NotPackaged,

		Disabled,
		Enabled,

		/// <summary>the user switched it off in Settings > Apps > Startup; only the user can switch it on again there</summary>
		DisabledByUser,

		DisabledByPolicy,
		EnabledByPolicy,

		/// <summary>Windows did not answer (the task is not declared in the package, or the call failed)</summary>
		Unknown
	}

	/// <summary>The part of Windows that holds the startup task, so that the rules around it can be tested.</summary>
	public interface IStartupTaskApi
	{
		Task<StartupState> GetStateAsync();

		Task<StartupState> RequestEnableAsync();

		Task DisableAsync();
	}

	/// <summary>
	/// "Start with Windows" for the packaged program. A Store app has no Run key to write: it declares a startup task in its manifest
	/// (<c>desktop:StartupTask</c>, switched off by default) and the user switches it on - here or in Settings > Apps > Startup.
	/// </summary>
	public sealed class StartupService
	{
		/// <summary>The TaskId of the startup task in the manifest (package\AppxManifest.template.xml).</summary>
		public const string TaskId = "EventMessengerStartup";

		private readonly IStartupTaskApi api;

		/// <param name="api">null: the real Windows startup task when packaged, otherwise none</param>
		public StartupService(IStartupTaskApi api = null)
		{
			this.api = api ?? (AppEnvironment.IsPackaged ? new WindowsStartupTaskApi() : null);
		}

		/// <summary>false for a plain exe: there is nothing to switch.</summary>
		public bool IsAvailable { get { return api != null; } }

		public static bool IsOn(StartupState state)
		{
			return state == StartupState.Enabled || state == StartupState.EnabledByPolicy;
		}

		/// <summary>Whether this program may switch the task (it may not when the user or a policy decided otherwise).</summary>
		public static bool CanChange(StartupState state)
		{
			return state == StartupState.Disabled || state == StartupState.Enabled;
		}

		public async Task<StartupState> GetStateAsync()
		{
			if (api == null)
				return StartupState.NotPackaged;

			try
			{
				return await api.GetStateAsync();
			}
			catch (Exception ex)
			{
				LogWriter.CreateLogEntry("Startup task: state not available: " + ex.Message);
				return StartupState.Unknown;
			}
		}

		/// <summary>Switches the task on or off as far as Windows allows and returns the state it ends up in.</summary>
		public async Task<StartupState> SetEnabledAsync(bool enable)
		{
			var state = await GetStateAsync();

			if (api == null || !CanChange(state) || IsOn(state) == enable)
				return state;

			try
			{
				if (enable)
					return await api.RequestEnableAsync();

				await api.DisableAsync();
			}
			catch (Exception ex)
			{
				LogWriter.CreateLogEntry("Startup task: could not be changed: " + ex.Message);
			}

			return await GetStateAsync();
		}

		/// <summary>
		/// Whether Windows started this process because of the startup task (at logon) and not the user. The task passes no command
		/// line arguments, so the activation kind is the only mark.
		/// </summary>
		public static bool StartedByStartupTask()
		{
			if (!AppEnvironment.IsPackaged)
				return false;

			try
			{
				return AppInstance.GetActivatedEventArgs()?.Kind == ActivationKind.StartupTask;
			}
			catch (Exception ex)
			{
				LogWriter.CreateLogEntry("Startup task: activation kind not available: " + ex.Message);
				return false;
			}
		}
	}

	internal sealed class WindowsStartupTaskApi : IStartupTaskApi
	{
		public async Task<StartupState> GetStateAsync()
		{
			var task = await StartupTask.GetAsync(StartupService.TaskId);
			return Map(task.State);
		}

		public async Task<StartupState> RequestEnableAsync()
		{
			var task = await StartupTask.GetAsync(StartupService.TaskId);
			return Map(await task.RequestEnableAsync());
		}

		public async Task DisableAsync()
		{
			var task = await StartupTask.GetAsync(StartupService.TaskId);
			task.Disable();
		}

		private static StartupState Map(StartupTaskState state)
		{
			switch (state)
			{
				case StartupTaskState.Disabled: return StartupState.Disabled;
				case StartupTaskState.Enabled: return StartupState.Enabled;
				case StartupTaskState.DisabledByUser: return StartupState.DisabledByUser;
				case StartupTaskState.DisabledByPolicy: return StartupState.DisabledByPolicy;
				case StartupTaskState.EnabledByPolicy: return StartupState.EnabledByPolicy;
				default: return StartupState.Unknown;
			}
		}
	}
}
