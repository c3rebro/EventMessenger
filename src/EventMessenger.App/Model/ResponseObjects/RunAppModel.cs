/*
 * Created by SharpDevelop.
 * Date: 20.03.2017
 * Time: 15:11
 *
 */
namespace EventMessenger.Model
{
    /// <summary>
    /// The editing model of a "start a program" response. Starting is done by <c>AppLauncher</c> (Core) from the
    /// <c>RunAppResponseConfig</c> that <c>ConfigMapper.ToRunAppConfig</c> makes of this model.
    /// </summary>
    public class RunAppModel
    {
        public RunAppModel()
        {
        }

        public RunAppModel(string exePath, string argList)
        {
            Arguments = argList;
            AppPath = exePath;
        }

        /// <summary>Full path of the program.</summary>
        public string AppPath { get; set; } = "";

        /// <summary>The arguments as one text; every argument may contain $placeholders.</summary>
        public string Arguments { get; set; } = "";

        /// <summary>Empty = the folder of the program.</summary>
        public string WorkingDirectory { get; set; } = "";

        /// <summary>The program is stopped after this many seconds.</summary>
        public int TimeoutSeconds { get; set; } = 30;

        /// <summary>SHA-256 of the program as the user approved it; only exactly that file is started.</summary>
        public string ApprovedSha256 { get; set; }
    }
}
