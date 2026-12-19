using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

using EventMessenger.Connector;

namespace EventMessenger.Service
{
	/// <summary>
	/// Where the program runs: as a packaged (MSIX / Store) app or as a plain exe, and the paths that follow from it.
	/// </summary>
	internal static class AppEnvironment
	{
		private const int AppModelErrorNoPackage = 15700;
		private const int ErrorInsufficientBuffer = 122;

		private static readonly Lazy<string> familyName = new Lazy<string>(ReadPackageFamilyName);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
		private static extern int GetCurrentPackageFamilyName(ref int length, StringBuilder name);

		/// <summary>Whether this process has a package identity (it was started from an installed MSIX package).</summary>
		public static bool IsPackaged { get { return PackageFamilyName != null; } }

		/// <summary>The package family name (e.g. "EventMessenger.Dev_abc123"), null when not packaged.</summary>
		public static string PackageFamilyName { get { return familyName.Value; } }

		/// <summary>The connector that comes with the program (null-safe: it exists only when it was built and bundled).</summary>
		public static string ConnectorSourcePath
		{
			get { return Path.Combine(AppContext.BaseDirectory, "Connector", ConnectorInstaller.FileName); }
		}

		/// <summary>
		/// The folder of config.json and the log as the program sees it (<c>%LOCALAPPDATA%\EventMessenger</c>).
		/// </summary>
		public static string DataFolder { get { return ConfigService.DefaultDirectory; } }

		/// <summary>
		/// The same folder as Explorer sees it. A packaged app's writes to %LOCALAPPDATA% land in the package's private store
		/// (<c>%LOCALAPPDATA%\Packages\&lt;family&gt;\LocalCache\Local\...</c>), so the plain path would show the wrong (or no) folder.
		/// </summary>
		public static string DataFolderOnDisk
		{
			get { return OnDisk(DataFolder, PackageFamilyName, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)); }
		}

		/// <summary>The path mapping of <see cref="DataFolderOnDisk"/>, separate so that it can be tested.</summary>
		internal static string OnDisk(string dataFolder, string packageFamilyName, string localAppData)
		{
			if (packageFamilyName == null)
				return dataFolder;

			var relative = Path.GetRelativePath(localAppData, dataFolder);

			if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
				return dataFolder;          // not below LOCALAPPDATA: not redirected

			return Path.Combine(localAppData, "Packages", packageFamilyName, "LocalCache", "Local", relative);
		}

		private static string ReadPackageFamilyName()
		{
			try
			{
				var length = 0;
				var rc = GetCurrentPackageFamilyName(ref length, null);

				if (rc == AppModelErrorNoPackage)
					return null;

				if (rc != ErrorInsufficientBuffer)
					return null;

				var name = new StringBuilder(length);
				return GetCurrentPackageFamilyName(ref length, name) == 0 ? name.ToString() : null;
			}
			catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
			{
				return null;
			}
		}
	}
}
