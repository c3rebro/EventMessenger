using System;
using System.IO;
using System.Text;

namespace EventMessenger
{
	/// <summary>
	/// Appends problems to %LOCALAPPDATA%\EventMessenger\log\log.txt. Never throws (a failing log must not take the program down).
	/// Every entry is written completely before the call returns, entries get a time stamp, and the file is rotated at 1 MB
	/// (log.1.txt keeps the previous file).
	/// </summary>
	public static class LogWriter
	{
		private const long MaxBytes = 1024 * 1024;

		private static readonly object Gate = new object();

		private static readonly string LogFileName = "log.txt";

		/// <summary>The folder the log is written to; tests point it somewhere else.</summary>
		internal static string Directory { get; set; } =
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EventMessenger", "log");

		/// <summary>
		/// something went wrong -> tell me what it was
		/// </summary>
		/// <param name="entry"></param>
		public static void CreateLogEntry(string entry)
		{
			try
			{
				lock(Gate)
				{
					System.IO.Directory.CreateDirectory(Directory);
					var path = Path.Combine(Directory, LogFileName);

					if(File.Exists(path) && new FileInfo(path).Length > MaxBytes)
						File.Copy(path, Path.Combine(Directory, "log.1.txt"), true);

					if(File.Exists(path) && new FileInfo(path).Length > MaxBytes)
						File.Delete(path);

					var line = string.Format("{0:yyyy-MM-dd HH:mm:ss} {1}{2}", DateTime.Now, (entry ?? string.Empty).Replace("\r\n", "; ").Replace("\n", "; "), Environment.NewLine);
					File.AppendAllText(path, line, Encoding.UTF8);
				}
			}
			catch(Exception)
			{
				// logging must never be the reason for a second problem
			}
		}
	}
}
