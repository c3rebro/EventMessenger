using System;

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

		public ConnectorService(ConfigService config)
			: this(config, new ConnectorInstaller(AppEnvironment.ConnectorSourcePath, ConnectorInstaller.DefaultFolder, null, LogWriter.CreateLogEntry))
		{
		}

		public ConnectorService(ConfigService config, ConnectorInstaller installer)
		{
			this.config = config;
			this.installer = installer;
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
