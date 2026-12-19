using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using EventMessenger.Configuration;
using EventMessenger.EventObjects;
using EventMessenger.Legacy;
using EventMessenger.Model;

namespace EventMessenger.Service
{
	/// <summary>
	/// Owns the saved configuration (config.json): loads it at start, hands the editing models to the UI and writes them back.
	/// A damaged file is reported and never overwritten; if there is no config.json yet but a database.xml of the original program,
	/// that is imported once (the old files stay untouched).
	/// </summary>
	/// <remarks>
	/// The Telegram bots (token, name, users) are part of the configuration and owned here, not by the responses that use them:
	/// a response only names the bot (<see cref="BotConfig.Id"/>). The users of a bot change while the program runs (people write to
	/// the bot) on threads of the Telegram sessions, so everything that touches the configuration is under one lock.
	/// </remarks>
	public sealed class ConfigService
	{
		public const string ConfigFileName = "config.json";
		public const string LegacyDatabaseFileName = "database.xml";
		public const string LegacySettingsFileName = "settings.xml";

		private readonly object gate = new object();
		private readonly ISecretProtector protector;
		private readonly ConfigStore store;
		private readonly string directory;
		private readonly List<string> warnings = new List<string>();

		private AppConfig current = new AppConfig();

		public static string DefaultDirectory
		{
			get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EventMessenger"); }
		}

		public ConfigService() : this(DefaultDirectory, new DpapiSecretProtector())
		{
		}

		internal ConfigService(string directory, ISecretProtector protector)
		{
			this.directory = directory;
			this.protector = protector;
			store = new ConfigStore(Path.Combine(directory, ConfigFileName), protector);

			Load();
		}

		/// <summary>The bots were added or removed, or another configuration was opened (not: their users changed).</summary>
		public event EventHandler BotsChanged;

		/// <summary>The live settings (language, pipe access). Call <see cref="SaveSettings"/> after changing them.</summary>
		public AppSettings Settings { get { return current.Settings; } }

		/// <summary>Set when config.json could not be read. Saving is disabled so the file is not overwritten.</summary>
		public string LoadError { get; private set; }

		public bool CanSave { get { return LoadError == null; } }

		/// <summary>True when this start converted the original program's database.xml into config.json.</summary>
		public bool ImportedFromLegacy { get; private set; }

		/// <summary>Things worth telling the user: secrets that could not be decrypted, skipped items of an import, ...</summary>
		public IReadOnlyList<string> Warnings { get { return warnings; } }

		public string ConfigFilePath { get { return store.FilePath; } }

		private void Load()
		{
			try
			{
				var result = store.Load();
				current = result.Config;
				warnings.AddRange(result.Warnings);

				if (!result.FileExisted)
					TryImportLegacyOnFirstRun();
			}
			catch (ConfigLoadException ex)
			{
				LoadError = ex.Message;
				current = new AppConfig();
			}
		}

		private void TryImportLegacyOnFirstRun()
		{
			var legacyDatabase = Path.Combine(directory, LegacyDatabaseFileName);

			if (!File.Exists(legacyDatabase))
				return;

			try
			{
				var imported = LegacyDatabaseImporter.ImportFile(legacyDatabase);
				current = imported.Config;
				warnings.AddRange(imported.Warnings);

				var legacySettings = Path.Combine(directory, LegacySettingsFileName);
				if (File.Exists(legacySettings))
					current.Settings = LegacyDatabaseImporter.ImportSettingsFile(legacySettings);

				store.Save(current);
				ImportedFromLegacy = true;
			}
			catch (Exception ex) when (ex is System.Xml.XmlException || ex is IOException || ex is UnauthorizedAccessException)
			{
				warnings.Add("The existing database.xml could not be imported: " + ex.Message);
				current = new AppConfig();
			}
		}

		/// <summary>Creates fresh editing models for the loaded rules.</summary>
		public List<EventObjectModel> CreateEventModels()
		{
			lock (gate)
				return ConfigMapper.ToEventModels(current, warnings);
		}

		public void SaveSettings()
		{
			lock (gate)
			{
				if (CanSave)
					store.Save(current);
			}
		}

		/// <summary>Writes the rules (and the settings) to config.json. Does nothing while <see cref="CanSave"/> is false.</summary>
		/// <returns>things that could not be saved</returns>
		public List<string> Save(IEnumerable<EventObjectModel> events)
		{
			var problems = new List<string>();

			lock (gate)
			{
				if (!CanSave)
					return problems;

				current = ConfigMapper.ToConfig(events, current.Settings, current, problems);
				store.Save(current);
			}

			return problems;
		}

		/// <summary>Reads a configuration file chosen by the user: a config.json or the XML database of the original program.</summary>
		/// <returns>the rules as editing models; the service now holds this configuration (call <see cref="Save"/> to keep it)</returns>
		public List<EventObjectModel> Open(string path, List<string> problems)
		{
			AppConfig opened;

			if (string.Equals(Path.GetExtension(path), ".xml", StringComparison.OrdinalIgnoreCase))
			{
				var imported = LegacyDatabaseImporter.ImportFile(path);
				problems.AddRange(imported.Warnings);
				opened = imported.Config;
			}
			else
			{
				var loaded = new ConfigStore(path, protector).Load();
				problems.AddRange(loaded.Warnings);
				opened = loaded.Config;
			}

			List<EventObjectModel> models;

			lock (gate)
			{
				opened.Settings = current.Settings;     // language etc. belong to this installation, not to the opened file
				current = opened;
				models = ConfigMapper.ToEventModels(current, problems);
			}

			BotsChanged?.Invoke(this, EventArgs.Empty);
			return models;
		}

		/// <summary>Writes a copy of the configuration to a file of the user's choice. Secrets stay bound to this Windows account.</summary>
		public List<string> Export(string path, IEnumerable<EventObjectModel> events)
		{
			var problems = new List<string>();

			lock (gate)
				new ConfigStore(path, protector).Save(ConfigMapper.ToConfig(events, current.Settings, current, problems));

			return problems;
		}

		// ------------------------------------------------------------------ Telegram bots

		/// <summary>The configured bots as copies: changing them changes nothing, use the methods below.</summary>
		public List<BotConfig> GetBots()
		{
			lock (gate)
				return current.Bots.Select(Copy).ToList();
		}

		/// <summary>Adds a bot and saves. The same token cannot be added twice (two pollers of one token fight each other).</summary>
		public BotConfig AddBot(string name, string token)
		{
			BotConfig added;

			lock (gate)
			{
				if (current.Bots.Any(b => b.Token.Value == token))
					throw new InvalidOperationException("This bot is already configured.");

				added = new BotConfig { Name = name, Token = token };
				current.Bots.Add(added);
				SaveQuietly();
				added = Copy(added);
			}

			BotsChanged?.Invoke(this, EventArgs.Empty);
			return added;
		}

		/// <summary>Removes a bot with its users and saves. Responses that still name it are dropped on the next save.</summary>
		public void RemoveBot(Guid botId)
		{
			lock (gate)
			{
				current.Bots.RemoveAll(b => b.Id == botId);
				SaveQuietly();
			}

			BotsChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Stores the users of a bot (called whenever the Telegram session changes them) and saves.</summary>
		public void SetBotUsers(Guid botId, IEnumerable<BotUserConfig> users)
		{
			lock (gate)
			{
				var bot = current.Bots.FirstOrDefault(b => b.Id == botId);

				if (bot == null)
					return;         // removed in the meantime

				bot.Users = users.Select(u => new BotUserConfig { ChatId = u.ChatId, Status = u.Status, Name = u.Name, Unreachable = u.Unreachable }).ToList();
				SaveQuietly();
			}
		}

		// called from threads that cannot show a message: a failure is logged, the in-memory state stays and the next save writes it
		private void SaveQuietly()
		{
			if (!CanSave)
				return;

			try
			{
				store.Save(current);
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				LogWriter.CreateLogEntry("The configuration could not be saved: " + ex.Message);
			}
		}

		private static BotConfig Copy(BotConfig bot)
		{
			return new BotConfig
			{
				Id = bot.Id,
				Name = bot.Name,
				Token = bot.Token,
				Users = bot.Users.Select(u => new BotUserConfig { ChatId = u.ChatId, Status = u.Status, Name = u.Name, Unreachable = u.Unreachable }).ToList()
			};
		}
	}
}
