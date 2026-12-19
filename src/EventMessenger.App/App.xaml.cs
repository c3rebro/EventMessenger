using EventMessenger.Service;
using System;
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

			base.OnStartup(e);
		}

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

			return services.BuildServiceProvider();
		}
	}
}
