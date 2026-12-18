using System;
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
		/// <summary>
		/// The application's service provider. Created on first access (before the first window binds to it).
		/// </summary>
		public static IServiceProvider Services { get; } = ConfigureServices();

		private static IServiceProvider ConfigureServices()
		{
			var services = new ServiceCollection();

			services.AddSingleton<MainWindowViewModel>();

			return services.BuildServiceProvider();
		}
	}
}
