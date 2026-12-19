using System;

namespace EventMessenger.Service
{
	/// <summary>
	/// The texts of the user interface that are looked up in code (the XAML does it with the <c>Localization</c> converter): from the
	/// resource files, in the language of the settings.
	/// </summary>
	public static class UiTexts
	{
		/// <summary>Where the texts come from; tests replace it (the default needs the running application for the language).</summary>
		internal static Func<string, string> Lookup = key =>
		{
			using (var resources = new ResourceLoader())
				return resources.getResource(key);
		};

		/// <summary>The text of a resource key, with the values put into its {0}, {1}, ... A missing key gives the key itself.</summary>
		public static string Text(string key, params object[] args)
		{
			var format = Lookup(key) ?? key;

			try
			{
				return args.Length == 0 ? format : string.Format(format, args);
			}
			catch (FormatException)
			{
				return format;      // a broken translation must not break the message
			}
		}
	}
}
