using EventMessenger.Service;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using EventMessenger.ViewModel;
using Microsoft.Extensions.DependencyInjection;

namespace EventMessenger
{
	/// <summary>
	/// Interaction logic for App.xaml
	/// </summary>
	public partial class App : Application
	{
		protected override void OnStartup(StartupEventArgs e)
		{
			// an unattended tray program: an unexpected error in one notification must not end the whole program
			DispatcherUnhandledException += (s, args) =>
			{
				LogWriter.CreateLogEntry("Unhandled error: " + args.Exception);
				args.Handled = true;
			};

			TaskScheduler.UnobservedTaskException += (s, args) =>
			{
				LogWriter.CreateLogEntry("Unobserved task error: " + args.Exception);
				args.SetObserved();
			};

			// one program per Windows session: a second start asks the first one to show its window and ends
			singleInstance = new SingleInstance();

			if (!singleInstance.IsFirst)
			{
				singleInstance.SignalFirstInstance();
				singleInstance.Dispose();
				singleInstance = null;
				Shutdown();
				return;
			}

			// started by the startup task at logon: straight to the tray, no window
			var toTray = StartupService.StartedByStartupTask() || e.Args.Contains("--minimized");

			base.OnStartup(e);

			// the window creates its view model (the data context is the locator's Main), so the window comes first
			var window = new MainWindow();
			MainWindow = window;
			var viewModel = Services.GetRequiredService<MainWindowViewModel>();

			if (!toTray)
				window.Show();

			viewModel.Start(toTray);

			singleInstance.ShowRequested += () => Dispatcher.BeginInvoke(new Action(viewModel.ShowMainWindow));
			singleInstance.StartListening();
		}

		protected override void OnExit(ExitEventArgs e)
		{
			singleInstance?.Dispose();
			base.OnExit(e);
		}

		private SingleInstance singleInstance;

		/// <summary>
		/// The application's service provider. Created on first access (before the first window binds to it).
		/// </summary>
		public static IServiceProvider Services { get; } = ConfigureServices();

		private static IServiceProvider ConfigureServices()
		{
			var services = new ServiceCollection();

			services.AddSingleton<ConfigService>(_ => new ConfigService());
			services.AddSingleton<MainWindowViewModel>();
			services.AddSingleton<TelegramService>();
			services.AddSingleton<ResponseService>();
			services.AddSingleton<ConnectorService>(sp => new ConnectorService(sp.GetRequiredService<ConfigService>()));
			services.AddSingleton<StartupService>(_ => new StartupService());

			return services.BuildServiceProvider();
		}
	}
}
