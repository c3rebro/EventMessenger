using System.IO;
using System.Runtime.CompilerServices;
using EventMessenger.Service;

namespace EventMessenger.Tests.Support
{
    internal static class TestEnvironment
    {
        /// <summary>
        /// The program reads its language and writes its log through the running application, i.e. in this machine's real configuration
        /// folder. Tests must touch neither: texts come back as the resource key (so a test says what was meant), and the log goes to a
        /// folder of its own in the temp directory.
        /// </summary>
        [ModuleInitializer]
        internal static void Initialize()
        {
            UiTexts.Lookup = key => key;
            ResourceLoader.LanguageSource = () => "english";
            LogWriter.Directory = Path.Combine(Path.GetTempPath(), "em-test-log-" + System.Diagnostics.Process.GetCurrentProcess().Id);
        }
    }
}
