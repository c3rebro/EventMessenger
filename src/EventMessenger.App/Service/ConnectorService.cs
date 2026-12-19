using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using EventMessenger.Connector;

namespace EventMessenger.Service
{
	/// <summary>
	/// The connector (event_cmd.exe) as the program manages it: the user installs it on request, an update of the program brings the
	/// new version along only if the user installed it before, and removing it is always possible. Nothing happens on its own
	/// before the user chose to install - the program must not write into another vendor's folder unasked.
	/// </summary>
	public sealed class ConnectorService
	{
		private readonly ConfigService config;
		private readonly ConnectorInstaller installer;
		private readonly Func<SmartAppControlState> readSmartAppControl;
		private readonly Func<string, CancellationToken, Task<ConnectorRunResult>> run;

		public ConnectorService(ConfigService config)
			: this(config, new ConnectorInstaller(AppEnvironment.ConnectorSourcePath, ConnectorInstaller.DefaultFolder, null, LogWriter.CreateLogEntry))
		{
		}

		/// <param name="readSmartAppControl">replaceable for tests; by default the registry of this computer</param>
		/// <param name="run">replaceable for tests; by default starts the connector without arguments (<see cref="ConnectorRunCheck"/>)</param>
		public ConnectorService(ConfigService config, ConnectorInstaller installer, Func<SmartAppControlState> readSmartAppControl = null,
			Func<string, CancellationToken, Task<ConnectorRunResult>> run = null)
		{
			this.config = config;
			this.installer = installer;
			this.readSmartAppControl = readSmartAppControl ?? SmartAppControl.Read;
			this.run = run ?? ((path, token) => ConnectorRunCheck.RunAsync(path, null, token));
		}

		public string TargetFolder { get { return installer.TargetFolder; } }

		public ConnectorStatus GetStatus()
		{
			return installer.GetStatus();
		}

		/// <summary>Installs or updates the connector; a success is remembered, so that later updates of the program update it too.</summary>
		public ConnectorResult Install()
		{
			var result = installer.Install();

			if (result.Success)
				SetManaged(true);

			return result;
		}

		/// <summary>Removes the connector; a success is remembered, so that no update brings it back.</summary>
		public ConnectorResult Remove()
		{
			var result = installer.Remove();

			if (result.Success)
				SetManaged(false);

			return result;
		}

		public ConnectorResult Export(string folder)
		{
			return installer.Export(folder);
		}

		public SmartAppControlState GetSmartAppControl()
		{
			return readSmartAppControl();
		}

		/// <summary>SHA-256 of the connector that comes with the program (what an administrator's App Control policy would name); null when it is missing.</summary>
		public string GetConnectorSha256()
		{
			try
			{
				using (var stream = File.OpenRead(installer.SourcePath))
					return Convert.ToHexString(SHA256.HashData(stream));
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				return null;
			}
		}

		/// <summary>
		/// Starts the installed connector once without arguments (it only ends with exit code 3) to see whether Windows lets it run.
		/// A program that is not this program's connector - another event_cmd.exe, nothing at all - is never started.
		/// </summary>
		/// <returns>null when there is no connector of this program to test</returns>
		public async Task<ConnectorRunResult> CheckRunsAsync(CancellationToken cancellationToken = default)
		{
			var status = installer.GetStatus();

			if (status.State != ConnectorState.Current && status.State != ConnectorState.Outdated && status.State != ConnectorState.Newer)
				return null;

			return await run(status.TargetPath, cancellationToken);
		}

		/// <summary>Whether the result means that Windows (Smart App Control or a policy) is the reason the connector cannot run.</summary>
		public static bool LooksBlocked(ConnectorRunResult result, SmartAppControlState smartAppControl)
		{
			return result != null
				&& (result.Outcome == ConnectorRunOutcome.Blocked
					|| (result.Outcome == ConnectorRunOutcome.CouldNotStart && SmartAppControl.IsActive(smartAppControl)));
		}

		/// <summary>
		/// At program start: puts the newer connector of this program in place if - and only if - the user installed the connector
		/// before and it is outdated. A foreign event_cmd.exe, a newer one, a missing one are never touched.
		/// </summary>
		/// <returns>null when there was nothing to do</returns>
		public ConnectorResult UpdateIfManaged()
		{
			if (!config.Settings.ConnectorManaged)
				return null;

			if (installer.GetStatus().State != ConnectorState.Outdated)
				return null;

			return installer.Install();
		}

		/// <summary>
		/// Whether the one-time hint "install the connector to receive events" is due: LSM is there, nothing of ours is, and the
		/// user has not seen the hint yet.
		/// </summary>
		public bool IsHintDue()
		{
			return !config.Settings.ConnectorHintShown && installer.GetStatus().State == ConnectorState.NotInstalled;
		}

		public void MarkHintShown()
		{
			if (config.Settings.ConnectorHintShown)
				return;

			config.Settings.ConnectorHintShown = true;
			config.SaveSettings();
		}

		private void SetManaged(bool managed)
		{
			if (config.Settings.ConnectorManaged == managed)
				return;

			config.Settings.ConnectorManaged = managed;
			config.SaveSettings();
		}
	}
}
