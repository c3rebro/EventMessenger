using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;

using EventMessenger.Configuration;
using EventMessenger.EventObjects;
using EventMessenger.Model.ResponseObjects;

namespace EventMessenger.Model
{
	/// <summary>
	/// Converts between the saved configuration (<see cref="AppConfig"/>, config.json) and the editing models the dialogs and the
	/// data grid work with (<see cref="EventObjectModel"/> and friends). The Telegram bots are not part of the models: they belong to the
	/// configuration (<see cref="AppConfig.Bots"/>) and a Telegram response only names its bot by id.
	/// </summary>
	public static class ConfigMapper
	{
		private const string DontCare = "$dont care";

		// ------------------------------------------------------------------ config -> models

		public static List<EventObjectModel> ToEventModels(AppConfig config, List<string> warnings = null)
		{
			warnings = warnings ?? new List<string>();

			var botsById = config.Bots.ToDictionary(b => b.Id);

			var models = new List<EventObjectModel>();

			foreach (var rule in config.Events)
			{
				var model = new EventObjectModel
				{
					Name = rule.Name,
					Description = rule.Description,
					IsEnabled = rule.Enabled,
					Type = LegacyType(rule.Kind),
					EventObjectID = IdToInt(rule.Id)
				};

				switch (rule.Kind)
				{
					case EventKind.Unlocking:
						model.TransponderModel = new TransponderModel(
							Wild(rule.Transponder?.Name), Wild(rule.Transponder?.Phi),
							new ObservableCollection<LockModel>(rule.Locks.Select(ToLockModel)))
						{
							SelectedTransponderTriggerType = LegacyAccess(rule.Transponder?.Access ?? AccessFilter.Both)
						};
						break;

					case EventKind.DoorMonitoring:
						model.TransponderModel = new TransponderModel(DontCare, DontCare,
							new ObservableCollection<LockModel>(rule.Locks.Select(ToLockModel)));
						break;

					case EventKind.Input:
						if (rule.Input != null)
							model.InputModel = new InputModel(rule.Input.Input, rule.Input.Edge, rule.Input.Address);
						break;
				}

				foreach (var response in rule.Responses)
				{
					var converted = ToResponseModel(response, botsById, rule.Name, warnings);
					if (converted != null)
						model.ResponseCollection.Add(converted);
				}

				models.Add(model);
			}

			return models;
		}

		private static LockModel ToLockModel(LockFilterConfig filter)
		{
			var model = new LockModel(Wild(filter.Phi), Wild(filter.Name));

			foreach (var trigger in filter.Triggers)
				model.DoorMonitoringTrigger.Add(trigger);

			return model;
		}

		private static ResponseObjectModel ToResponseModel(ResponseConfig response, Dictionary<Guid, BotConfig> bots, string ruleName, List<string> warnings)
		{
			var model = new ResponseObjectModel
			{
				ResponseName = response.Name,
				ResponseDescription = response.Description,
				IsEnabled = response.Enabled,
				HasConfiguration = true,
				ResponseObjectID = IdToInt(response.Id),
				HasSchedule = response.Schedule != null
			};

			if (response.Schedule != null)
			{
				foreach (var window in response.Schedule)
					model.Scheduler.Schedule.Add(new Period(window.Begin, window.End) { RepeatType = window.Repeat });
			}

			switch (response)
			{
				case TelegramResponseConfig telegram:
					if (!bots.TryGetValue(telegram.BotId, out var bot))
					{
						warnings.Add(string.Format("The Telegram response '{0}' of event '{1}' refers to an unknown bot and was skipped.", response.Name, ruleName));
						return null;
					}

					model.ResponseType = GeneralResponseTypes.ResponseMessageTELEGRAM.ToString();
					model.ResponseObject = new TelegramBotObjectModel
					{
						MessageToSend = telegram.MessageTemplate ?? "",
						BotId = bot.Id,
						BotName = bot.Name
					};
					break;

				case EmailResponseConfig email:
					model.ResponseType = GeneralResponseTypes.ResponseMessageEMAIL.ToString();
					model.ResponseObject = new EMailResponseObjectModel
					{
						FromAddress = email.From,
						ToAddress = email.To,
						Subject = email.Subject,
						MessageBody = email.Body ?? "",
						SMTPServerName = email.SmtpServer,
						PortNumber = email.Port,
						IsSSLEnabled = email.UseSsl,
						UseDefaultCredentials = email.UseDefaultCredentials,
						SMTPCredentials = new NetworkCredential(email.UserName ?? "", email.Password.Value ?? "")
					};
					break;

				case KMTronicResponseConfig relay:
					var device = new KMTronicModel(relay.DeviceType, relay.Host, relay.Port, relay.UserName ?? "", relay.Password.Value ?? "");
					foreach (var contact in relay.Relays)
						device.RelayContactCollection.Add(new RelayContact { RelayNumber = contact.Number, Behavior = contact.Behavior, Time = contact.Seconds });

					model.ResponseType = GeneralResponseTypes.ResponseDeviceKMTronic.ToString();
					model.ResponseObject = device;
					break;

				case RunAppResponseConfig runApp:
					model.ResponseType = GeneralResponseTypes.ResponseRunApp.ToString();
					model.ResponseObject = new RunAppModel
					{
						AppPath = runApp.ExePath,
						Arguments = runApp.Arguments,
						WorkingDirectory = runApp.WorkingDirectory,
						TimeoutSeconds = runApp.TimeoutSeconds,
						ApprovedSha256 = runApp.ApprovedSha256
					};
					break;

				default:
					warnings.Add(string.Format("The response '{0}' of event '{1}' has an unsupported type and was skipped.", response.Name, ruleName));
					return null;
			}

			return model;
		}

		// ------------------------------------------------------------------ models -> config

		/// <param name="previous">the configuration that was loaded: its Telegram bots (with the users they learned meanwhile) are carried over, and Telegram responses may only name these</param>
		public static AppConfig ToConfig(IEnumerable<EventObjectModel> events, AppSettings settings, AppConfig previous = null, List<string> warnings = null)
		{
			warnings = warnings ?? new List<string>();

			var config = new AppConfig { Settings = settings };

			foreach (var model in events)
			{
				if (model == null)
					continue;

				var rule = new EventRuleConfig
				{
					Id = IntToId(model.EventObjectID),
					Name = model.Name ?? "",
					Description = model.Description ?? "",
					Enabled = model.IsEnabled
				};

				switch (model.Type)
				{
					case "UnlockingEvent":
						rule.Kind = EventKind.Unlocking;
						rule.Transponder = new TransponderFilterConfig
						{
							Name = Any(model.TransponderModel?.TransponderName),
							Phi = Any(model.TransponderModel?.TransponderPHI),
							Access = ConfigAccess(model.TransponderModel?.SelectedTransponderTriggerType)
						};
						break;

					case "DoorMonitoringEvent": rule.Kind = EventKind.DoorMonitoring; break;
					case "InputEvent": rule.Kind = EventKind.Input; break;
					case "GenericPipeEvent": rule.Kind = EventKind.GenericPipe; break;

					default:
						warnings.Add(string.Format("The event '{0}' has the unknown type '{1}' and was not saved.", model.Name, model.Type));
						continue;
				}

				if (rule.Kind is EventKind.Unlocking or EventKind.DoorMonitoring && model.TransponderModel?.LockModels != null)
				{
					foreach (var lockModel in model.TransponderModel.LockModels)
					{
						rule.Locks.Add(new LockFilterConfig
						{
							Name = Any(lockModel.LockName),
							Phi = Any(lockModel.LockPHI),
							Triggers = lockModel.DoorMonitoringTrigger?.ToList() ?? new List<string>()
						});
					}
				}

				if (rule.Kind == EventKind.Input && model.InputModel != null)
				{
					rule.Input = new InputFilterConfig
					{
						Input = model.InputModel.InputName,
						Edge = model.InputModel.InputTriggerType,
						Address = model.InputModel.Address ?? ""
					};
				}

				foreach (var response in model.ResponseCollection)
				{
					var converted = ToResponseConfig(response, previous, model.Name, warnings);
					if (converted != null)
						rule.Responses.Add(converted);
				}

				config.Events.Add(rule);
			}

			// the bots (with their users, which the Telegram sessions keep current) are not edited through the rules: carry them over
			if (previous != null)
				config.Bots.AddRange(previous.Bots);

			return config;
		}

		private static ResponseConfig ToResponseConfig(ResponseObjectModel response, AppConfig previous, string ruleName, List<string> warnings)
		{
			ResponseConfig converted;

			switch (response.ResponseObject)
			{
				case TelegramBotObjectModel telegram:
					if (previous == null || previous.Bots.All(b => b.Id != telegram.BotId))
					{
						warnings.Add(string.Format("The Telegram response '{0}' of event '{1}' names a bot that does not exist (any more) and was not saved.", response.ResponseName, ruleName));
						return null;
					}

					converted = new TelegramResponseConfig { BotId = telegram.BotId, MessageTemplate = NullIfEmpty(telegram.MessageToSend) };
					break;

				case EMailResponseObjectModel email:
					converted = ToEmailConfig(email);
					break;

				case KMTronicModel relay:
					converted = ToKMTronicConfig(relay);
					break;

				case RunAppModel runApp:
					converted = ToRunAppConfig(runApp);
					break;

				default:
					warnings.Add(string.Format("The response '{0}' of event '{1}' is not configured and was not saved.", response.ResponseName, ruleName));
					return null;
			}

			converted.Id = IntToId(response.ResponseObjectID);
			converted.Name = response.ResponseName ?? "";
			converted.Description = response.ResponseDescription ?? "";
			converted.Enabled = response.IsEnabled;

			if (response.HasSchedule)
			{
				converted.Schedule = (response.Scheduler?.Schedule ?? new ObservableCollection<Period>())
					.Select(p => new TimeWindowConfig { Begin = p.Begin, End = p.End, Repeat = p.RepeatType }).ToList();
			}

			return converted;
		}

		// ------------------------------------------------------------------ one response as the saved settings (also what is executed)

		/// <summary>The settings of an e-mail response as the sender needs them. Used for saving and for every mail that is sent.</summary>
		public static EmailResponseConfig ToEmailConfig(EMailResponseObjectModel email)
		{
			return new EmailResponseConfig
			{
				From = email.FromAddress ?? "",
				To = email.ToAddress ?? "",
				Subject = email.Subject ?? "",
				Body = NullIfEmpty(email.MessageBody),
				SmtpServer = email.SMTPServerName ?? "",
				Port = email.PortNumber,
				UseSsl = email.IsSSLEnabled,
				UseDefaultCredentials = email.UseDefaultCredentials,
				UserName = NullIfEmpty(email.SMTPCredentials?.UserName),
				Password = email.SMTPCredentials?.Password
			};
		}

		/// <summary>The settings of a relay response as the relay controller needs them.</summary>
		public static KMTronicResponseConfig ToKMTronicConfig(KMTronicModel relay)
		{
			var config = new KMTronicResponseConfig
			{
				DeviceType = relay.DeviceType,
				Host = relay.HostName ?? "",
				Port = relay.PortNumber,
				UserName = NullIfEmpty(relay.UserName),
				Password = relay.Password
			};

			foreach (var contact in relay.RelayContactCollection ?? new ObservableCollection<RelayContact>())
				config.Relays.Add(new RelayContactConfig { Number = contact.RelayNumber, Behavior = contact.Behavior, Seconds = contact.Time });

			return config;
		}

		/// <summary>The settings of a "start a program" response as the launcher needs them.</summary>
		public static RunAppResponseConfig ToRunAppConfig(RunAppModel app)
		{
			return new RunAppResponseConfig
			{
				ExePath = app.AppPath ?? "",
				Arguments = app.Arguments ?? "",
				WorkingDirectory = app.WorkingDirectory ?? "",
				TimeoutSeconds = app.TimeoutSeconds,
				ApprovedSha256 = NullIfEmpty(app.ApprovedSha256)
			};
		}

		// ------------------------------------------------------------------ small conversions

		private static string LegacyType(EventKind kind)
		{
			switch (kind)
			{
				case EventKind.Unlocking: return "UnlockingEvent";
				case EventKind.DoorMonitoring: return "DoorMonitoringEvent";
				case EventKind.Input: return "InputEvent";
				default: return "GenericPipeEvent";
			}
		}

		private static string LegacyAccess(AccessFilter access)
		{
			switch (access)
			{
				case AccessFilter.Granted: return Enum.GetName(typeof(AccessType), AccessType.AccessGranted);
				case AccessFilter.Denied: return Enum.GetName(typeof(AccessType), AccessType.AccessDenied);
				default: return Enum.GetName(typeof(AccessType), AccessType.TriggerBoth);
			}
		}

		private static AccessFilter ConfigAccess(string legacy)
		{
			switch (legacy)
			{
				case "AccessGranted": return AccessFilter.Granted;
				case "AccessDenied": return AccessFilter.Denied;
				default: return AccessFilter.Both;
			}
		}

		/// <summary>The editing models use the literal "$dont care" for "any".</summary>
		private static string Wild(string value)
		{
			return string.IsNullOrWhiteSpace(value) ? DontCare : value;
		}

		private static string Any(string value)
		{
			return string.IsNullOrWhiteSpace(value) || value == DontCare ? null : value;
		}

		private static string NullIfEmpty(string value)
		{
			return string.IsNullOrEmpty(value) ? null : value;
		}

		// the editing models identify rules/responses by an int; keep a stable Guid for the saved file
		private static Guid IntToId(int id)
		{
			return new Guid(id, 0, 0, new byte[8]);
		}

		private static int IdToInt(Guid id)
		{
			return BitConverter.ToInt32(id.ToByteArray(), 0);
		}
	}
}
