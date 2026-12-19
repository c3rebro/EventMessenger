using System;
using System.Threading;

namespace EventMessenger.Service
{
	/// <summary>
	/// Allows one running program per Windows session (the pipe EventMessenger listens on exists once) and lets a second start tell
	/// the first one to show its window instead of just disappearing.
	/// </summary>
	/// <remarks>
	/// The mutex is not <em>owned</em>: its existence is the signal (the first creator sees it did not exist before). That avoids
	/// thread affinity and abandoned-mutex states; Windows removes it when the first process ends, however it ends.
	/// </remarks>
	internal sealed class SingleInstance : IDisposable
	{
		private readonly Mutex mutex;
		private readonly EventWaitHandle showSignal;
		private readonly ManualResetEvent stop = new ManualResetEvent(false);
		private Thread listener;

		/// <param name="name">distinguishes independent instances (tests use their own)</param>
		public SingleInstance(string name = "EventMessenger")
		{
			// the signal first: whoever finds the mutex can then rely on the signal existing
			showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + name + ".Show");
			mutex = new Mutex(false, @"Local\" + name + ".Instance", out var createdNew);
			IsFirst = createdNew;
		}

		/// <summary>This process is the one that stays; false: another instance is already running.</summary>
		public bool IsFirst { get; }

		/// <summary>Another start asked for the window. Raised on a background thread.</summary>
		public event Action ShowRequested;

		/// <summary>The first instance begins to listen for <see cref="ShowRequested"/>.</summary>
		public void StartListening()
		{
			if (!IsFirst || listener != null)
				return;

			listener = new Thread(Listen) { IsBackground = true, Name = "SingleInstance" };
			listener.Start();
		}

		/// <summary>The second instance asks the first one to show its window.</summary>
		public void SignalFirstInstance()
		{
			showSignal.Set();
		}

		private void Listen()
		{
			var handles = new WaitHandle[] { showSignal, stop };

			while (WaitHandle.WaitAny(handles) == 0)
			{
				try
				{
					ShowRequested?.Invoke();
				}
				catch (Exception ex)
				{
					LogWriter.CreateLogEntry("Showing the window for a second start failed: " + ex.Message);
				}
			}
		}

		public void Dispose()
		{
			stop.Set();
			listener?.Join(TimeSpan.FromSeconds(2));

			stop.Dispose();
			showSignal.Dispose();
			mutex.Dispose();
		}
	}
}
