using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EventMessenger.Connector;
using EventMessenger.Service;
using Xunit;

namespace EventMessenger.Tests.Packaging
{
    /// <summary>
    /// The package manifest says things that the code has to agree with (the name of the executable, the id of the startup task, the
    /// platform version). Nothing here builds a package; the packaged behavior was verified on a loose registration.
    /// </summary>
    public class ManifestTests
    {
        private static readonly XNamespace Foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        private static readonly XNamespace Uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
        private static readonly XNamespace Desktop = "http://schemas.microsoft.com/appx/manifest/desktop/windows10";
        private static readonly XNamespace Restricted = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";

        private static string RepoFile(params string[] parts)
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());

                if (File.Exists(candidate))
                    return candidate;
            }

            throw new FileNotFoundException(Path.Combine(parts));
        }

        private static XDocument Manifest() => XDocument.Load(RepoFile("package", "AppxManifest.template.xml"));

        private static XElement Application() => Manifest().Root.Element(Foundation + "Applications").Element(Foundation + "Application");

        [Fact]
        public void The_manifest_starts_the_program_that_is_built()
        {
            var executable = Application().Attribute("Executable").Value;

            Assert.Equal(typeof(EventMessenger.App).Assembly.GetName().Name + ".exe", executable);
            Assert.Equal("Windows.FullTrustApplication", Application().Attribute("EntryPoint").Value);
        }

        [Fact]
        public void The_startup_task_is_the_one_the_code_asks_for_and_it_is_off_until_the_user_switches_it_on()
        {
            var extension = Application().Element(Foundation + "Extensions").Elements(Desktop + "Extension").Single();
            var task = extension.Element(Desktop + "StartupTask");

            Assert.Equal("windows.startupTask", extension.Attribute("Category").Value);
            Assert.Equal(StartupService.TaskId, task.Attribute("TaskId").Value);
            Assert.Equal("false", task.Attribute("Enabled").Value);
            Assert.Equal(Application().Attribute("Executable").Value, extension.Attribute("Executable").Value);
        }

        [Fact]
        public void The_only_capability_is_full_trust()
        {
            var capabilities = Manifest().Root.Element(Foundation + "Capabilities").Elements().ToList();

            var capability = Assert.Single(capabilities);
            Assert.Equal(Restricted + "Capability", capability.Name);
            Assert.Equal("runFullTrust", capability.Attribute("Name").Value);
        }

        [Fact]
        public void The_minimum_windows_version_is_the_platform_version_of_the_program()
        {
            var csproj = File.ReadAllText(RepoFile("src", "EventMessenger.App", "EventMessenger.App.csproj"));
            var platform = Regex.Match(csproj, @"<TargetFramework>net\d+\.\d+-windows(?<v>[\d.]+)</TargetFramework>").Groups["v"].Value;
            var family = Manifest().Root.Element(Foundation + "Dependencies").Element(Foundation + "TargetDeviceFamily");

            Assert.NotEmpty(platform);
            Assert.Equal("Windows.Desktop", family.Attribute("Name").Value);
            Assert.Equal(platform, family.Attribute("MinVersion").Value);
        }

        [Fact]
        public void The_package_declares_the_two_languages_of_the_program()
        {
            var languages = Manifest().Root.Element(Foundation + "Resources").Elements(Foundation + "Resource").Select(r => r.Attribute("Language").Value);

            Assert.Equal(new[] { "en-us", "de-de" }, languages);
        }

        [Fact]
        public void Every_placeholder_of_the_manifest_is_filled_in_by_the_build_script()
        {
            var template = File.ReadAllText(RepoFile("package", "AppxManifest.template.xml"));
            var script = File.ReadAllText(RepoFile("tools", "build-msix.ps1"));

            var placeholders = Regex.Matches(template, "@[A-Z_]+@").Select(m => m.Value).Distinct().ToList();

            Assert.NotEmpty(placeholders);
            Assert.All(placeholders, p => Assert.Contains("'" + p + "'", script));
        }

        [Fact]
        public void The_images_of_the_manifest_are_made_by_the_asset_script()
        {
            var template = File.ReadAllText(RepoFile("package", "AppxManifest.template.xml"));
            var script = File.ReadAllText(RepoFile("tools", "make-store-assets.ps1"));

            var images = Regex.Matches(template, @"Assets\\(?<name>[A-Za-z0-9]+)\.png").Select(m => m.Groups["name"].Value).Distinct().ToList();

            Assert.Equal(new[] { "StoreLogo", "Square150x150Logo", "Square44x44Logo" }.OrderBy(x => x), images.OrderBy(x => x));
            Assert.All(images, name => Assert.Contains("'" + name + ".png'", script));
        }

        [Fact]
        public void The_program_project_bundles_the_connector_where_the_code_looks_for_it()
        {
            var csproj = File.ReadAllText(RepoFile("src", "EventMessenger.App", "EventMessenger.App.csproj"));

            Assert.Contains(@"Link=""Connector\" + ConnectorInstaller.FileName + @"""", csproj);
            Assert.EndsWith(Path.Combine("Connector", ConnectorInstaller.FileName), AppEnvironment.ConnectorSourcePath);
        }

        [Fact]
        public void The_version_of_the_program_has_three_parts_so_that_the_package_version_can_end_in_zero()
        {
            var csproj = File.ReadAllText(RepoFile("src", "EventMessenger.App", "EventMessenger.App.csproj"));

            Assert.Matches(@"<Version>\d+\.\d+\.\d+</Version>", csproj);
        }
    }
}
