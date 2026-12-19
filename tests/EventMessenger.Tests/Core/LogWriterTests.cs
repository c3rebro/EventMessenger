using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace EventMessenger.Tests.Core
{
    [Collection("LogWriter")]   // LogWriter is process-wide state
    public class LogWriterTests
    {
        [Fact]
        public void Entries_are_complete_time_stamped_and_in_order()
        {
            using (var dir = new TempDirectory())
            {
                var before = LogWriter.Directory;
                LogWriter.Directory = dir.Path;
                try
                {
                    LogWriter.CreateLogEntry("first problem");
                    LogWriter.CreateLogEntry("second\r\nproblem");

                    var lines = File.ReadAllLines(dir.File("log.txt"));

                    Assert.Equal(2, lines.Length);
                    Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} first problem$", lines[0]);
                    Assert.EndsWith("second; problem", lines[1]);
                }
                finally
                {
                    LogWriter.Directory = before;
                }
            }
        }

        [Fact]
        public void Entries_from_many_threads_are_all_written()
        {
            using (var dir = new TempDirectory())
            {
                var before = LogWriter.Directory;
                LogWriter.Directory = dir.Path;
                try
                {
                    Parallel.For(0, 200, i => LogWriter.CreateLogEntry("entry " + i));

                    var lines = File.ReadAllLines(dir.File("log.txt"));
                    Assert.Equal(200, lines.Length);
                    Assert.Equal(200, lines.Select(l => l.Substring(20)).Distinct().Count());
                }
                finally
                {
                    LogWriter.Directory = before;
                }
            }
        }

        [Fact]
        public void A_large_log_is_rotated_and_keeps_the_previous_file()
        {
            using (var dir = new TempDirectory())
            {
                var before = LogWriter.Directory;
                LogWriter.Directory = dir.Path;
                try
                {
                    File.WriteAllText(dir.File("log.txt"), new string('x', 1024 * 1024 + 10));

                    LogWriter.CreateLogEntry("after rotation");

                    Assert.True(File.Exists(dir.File("log.1.txt")));
                    Assert.Single(File.ReadAllLines(dir.File("log.txt")));
                }
                finally
                {
                    LogWriter.Directory = before;
                }
            }
        }

        [Fact]
        public void A_log_that_cannot_be_written_never_throws()
        {
            var before = LogWriter.Directory;
            LogWriter.Directory = Path.Combine(Path.GetTempPath(), "em-no-such-drive-\0-invalid");
            try
            {
                LogWriter.CreateLogEntry("this goes nowhere");
            }
            finally
            {
                LogWriter.Directory = before;
            }
        }
    }
}
