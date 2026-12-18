using Microsoft.Extensions.DependencyInjection;

namespace EventMessenger.ViewModel
{
    /// <summary>
    /// Entry point for the XAML bindings: <c>DataContext="{Binding Source={StaticResource Locator}, Path=Main}"</c>.
    /// The view models are created by the application's service provider (see <see cref="App.Services"/>).
    /// </summary>
    public class ViewModelLocator
    {
        public MainWindowViewModel Main
        {
            get { return App.Services.GetRequiredService<MainWindowViewModel>(); }
        }
    }
}
