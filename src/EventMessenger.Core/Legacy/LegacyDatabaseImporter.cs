using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using EventMessenger.Configuration;

namespace EventMessenger.Legacy
{
    public sealed record LegacyImportResult(AppConfig Config, IReadOnlyList<string> Warnings);

    /// <summary>
    /// Converts the XML databases of the original application (database.xml, written by XmlSerializer, versions 0.2.x/0.3.x) into
    /// the new configuration. Reads the XML directly so it does not depend on the old model classes.
    /// </summary>
    public static class LegacyDatabaseImporter
    {
        private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

        private const string DontCare = "$dont care";

        public static LegacyImportResult ImportFile(string path)
        {
            return Import(XDocument.Load(path));
        }

        public static LegacyImportResult ImportXml(string xml)
        {
            return Import(XDocument.Parse(xml));
        }

        /// <summary>Reads the language and debug switch of the old settings.xml.</summary>
        public static AppSettings ImportSettingsFile(string path)
        {
            var settings = new AppSettings();
            var node = XDocument.Load(path).Descendants("defaultSettings").FirstOrDefault();

            if (node is null)
                return settings;

            var language = (string?)node.Attribute("defaultLanguage");
            if (language is "german" or "english")
                settings.Language = language;

            if (bool.TryParse((string?)node.Attribute("hasDebugConsole"), out var debug))
                settings.DebugConsole = debug;

            return settings;
        }

        private static LegacyImportResult Import(XDocument document)
        {
            var warnings = new List<string>();
            var config = new AppConfig();
            var bots = new Dictionary<string, BotConfig>(StringComparer.Ordinal);

            var root = document.Root;
            if (root is null || root.Name.LocalName != "EventAndTaskService")
            {
                warnings.Add("This is not a database of the original EventMessenger (root element EventAndTaskService expected); nothing was imported.");
                return new LegacyImportResult(config, warnings);
            }

            foreach (var item in root.Element("Collection")?.Elements() ?? Enumerable.Empty<XElement>())
            {
                var type = (string?)item.Attribute(Xsi + "type");

                if (type != "EventObjectModel")
                {
                    warnings.Add(string.Format("Skipped an item of type '{0}' (not supported any more).", type ?? "unknown"));
                    continue;
                }

                var rule = ImportEvent(item, bots, warnings);
                if (rule is not null)
                    config.Events.Add(rule);
            }

            config.Bots.AddRange(bots.Values);
            return new LegacyImportResult(config, warnings);
        }

        // ------------------------------------------------------------------ events

        private static EventRuleConfig? ImportEvent(XElement e, Dictionary<string, BotConfig> bots, List<string> warnings)
        {
            var name = Text(e, "Name") ?? "";
            var legacyType = Text(e, "Type");

            var kind = legacyType switch
            {
                "UnlockingEvent" => EventKind.Unlocking,
                "DoorMonitoringEvent" => EventKind.DoorMonitoring,
                "InputEvent" => EventKind.Input,
                "GenericPipeEvent" => EventKind.GenericPipe,
                _ => (EventKind?)null
            };

            if (kind is null)
            {
                warnings.Add(string.Format("Skipped the event '{0}': unknown event type '{1}'.", name, legacyType));
                return null;
            }

            var rule = new EventRuleConfig
            {
                Name = name,
                Description = Text(e, "Description") ?? "",
                Enabled = Bool(e, "IsEnabled", true),
                Kind = kind.Value
            };

            var transponder = e.Element("TransponderModel");

            if (kind is EventKind.Unlocking or EventKind.DoorMonitoring && transponder is not null)
            {
                if (kind == EventKind.Unlocking)
                {
                    rule.Transponder = new TransponderFilterConfig
                    {
                        Name = Any(Text(transponder, "TransponderName")),
                        Phi = Any(Text(transponder, "TransponderPHI")),
                        Access = ImportAccess(Text(transponder, "SelectedTransponderTriggerType"), name, warnings)
                    };
                }

                foreach (var lockModel in transponder.Element("LockModels")?.Elements("LockModel") ?? Enumerable.Empty<XElement>())
                {
                    rule.Locks.Add(new LockFilterConfig
                    {
                        Name = Any(Text(lockModel, "LockName")),
                        Phi = Any(Text(lockModel, "LockPHI")),
                        Triggers = (lockModel.Element("DoorMonitoringTrigger")?.Elements("string") ?? Enumerable.Empty<XElement>())
                            .Select(t => t.Value).ToList()
                    });
                }
            }

            var input = e.Element("InputModel");
            if (kind == EventKind.Input && input is not null)
            {
                rule.Input = new InputFilterConfig
                {
                    Input = Text(input, "InputName") ?? "Input1",
                    Edge = Text(input, "InputTriggerType") ?? "BothEdges",
                    Address = Text(input, "Address") ?? ""
                };
            }

            foreach (var response in e.Element("ResponseCollection")?.Elements("ResponseObjectModel") ?? Enumerable.Empty<XElement>())
            {
                var imported = ImportResponse(response, name, bots, warnings);
                if (imported is not null)
                    rule.Responses.Add(imported);
            }

            return rule;
        }

        private static AccessFilter ImportAccess(string? legacy, string eventName, List<string> warnings)
        {
            switch (legacy)
            {
                case "AccessGranted": return AccessFilter.Granted;
                case "AccessDenied": return AccessFilter.Denied;
                case "TriggerBoth": return AccessFilter.Both;
            }

            warnings.Add(string.Format("The event '{0}' has no access type; it now reacts to granted and denied access.", eventName));
            return AccessFilter.Both;
        }

        // ------------------------------------------------------------------ responses

        private static ResponseConfig? ImportResponse(XElement r, string eventName, Dictionary<string, BotConfig> bots, List<string> warnings)
        {
            var obj = r.Element("ResponseObject");
            var type = (string?)obj?.Attribute(Xsi + "type");
            var responseName = Text(r, "ResponseName") ?? "";

            ResponseConfig? response;

            switch (type)
            {
                case "TelegramBotObjectModel":
                    response = ImportTelegram(obj!, responseName, eventName, bots, warnings);
                    break;

                case "EMailResponseObjectModel":
                    response = ImportEmail(obj!, responseName, warnings);
                    break;

                case "KMTronicModel":
                    response = ImportKMTronic(obj!, responseName, warnings);
                    break;

                default:
                    warnings.Add(string.Format("Skipped the response '{0}' of event '{1}': it has no (supported) configuration.", responseName, eventName));
                    return null;
            }

            if (response is null)
                return null;

            response.Name = responseName;
            response.Description = Text(r, "ResponseDescription") ?? "";
            response.Enabled = Bool(r, "IsEnabled", true);

            if (Bool(r, "HasSchedule", false))
            {
                response.Schedule = (r.Element("Scheduler")?.Element("Schedule")?.Elements("Period") ?? Enumerable.Empty<XElement>())
                    .Select(p => new TimeWindowConfig
                    {
                        Begin = Date(p, "Begin"),
                        End = Date(p, "End"),
                        Repeat = Enum.TryParse<ScheduleRepeatType>(Text(p, "RepeatType"), out var repeat) ? repeat : ScheduleRepeatType.ScheduleRepeatNone
                    }).ToList();
            }

            return response;
        }

        private static ResponseConfig? ImportTelegram(XElement obj, string responseName, string eventName, Dictionary<string, BotConfig> bots, List<string> warnings)
        {
            var token = Text(obj, "Token");

            if (string.IsNullOrWhiteSpace(token))
            {
                warnings.Add(string.Format("Skipped the Telegram response '{0}' of event '{1}': it has no bot token.", responseName, eventName));
                return null;
            }

            if (!bots.TryGetValue(token, out var bot))
            {
                bot = new BotConfig { Name = Text(obj, "BotName") ?? "", Token = token };
                bots[token] = bot;
            }

            // responses used to carry their own copy of the user list; the bot owns one list now
            foreach (var user in obj.Element("TelegramUsers")?.Elements("TelegramUser") ?? Enumerable.Empty<XElement>())
            {
                if (!long.TryParse(Text(user, "chatID"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var chatId))
                    continue;

                var status = Text(user, "UserStatus") switch
                {
                    "UserIsAdmin" => BotUserStatus.Admin,
                    "UserIsRegistered" => BotUserStatus.Registered,
                    "UserIsBanned" => BotUserStatus.Banned,
                    _ => BotUserStatus.Pending
                };

                var existing = bot.Users.FirstOrDefault(u => u.ChatId == chatId);
                if (existing is null)
                    bot.Users.Add(new BotUserConfig { ChatId = chatId, Status = status });
                else if (Rank(status) > Rank(existing.Status))
                    existing.Status = status;
            }

            return new TelegramResponseConfig
            {
                BotId = bot.Id,
                MessageTemplate = NullIfEmpty(Text(obj, "MessageToSend"))
            };
        }

        // when copies disagree the "strongest" status wins
        private static int Rank(BotUserStatus status)
        {
            return status switch { BotUserStatus.Admin => 3, BotUserStatus.Registered => 2, BotUserStatus.Banned => 1, _ => 0 };
        }

        private static ResponseConfig ImportEmail(XElement obj, string responseName, List<string> warnings)
        {
            var response = new EmailResponseConfig
            {
                From = Text(obj, "FromAddress") ?? "",
                To = Text(obj, "ToAddress") ?? "",
                Subject = Text(obj, "Subject") ?? "",
                Body = NullIfEmpty(Text(obj, "MessageBody")),
                SmtpServer = Text(obj, "SMTPServerName") ?? "",
                Port = Int(obj, "PortNumber", 25),
                UseSsl = Bool(obj, "IsSSLEnabled", false),
                UseDefaultCredentials = Bool(obj, "UseDefaultCredentials", false),
                UserName = NullIfEmpty(Text(obj, "UserName"))
            };

            var encrypted = Text(obj, "Password");
            if (!string.IsNullOrWhiteSpace(encrypted))
            {
                var plain = LegacyPasswordCrypto.Decrypt(encrypted);

                if (plain is null)
                    warnings.Add(string.Format("The mail password of the response '{0}' could not be decrypted; please enter it again.", responseName));
                else if (plain != "0x0")        // the original program stored "0x0" for "no password"
                    response.Password = plain;
            }

            return response;
        }

        private static ResponseConfig ImportKMTronic(XElement obj, string responseName, List<string> warnings)
        {
            var response = new KMTronicResponseConfig
            {
                DeviceType = Enum.TryParse<KMTronicDeviceType>(Text(obj, "DeviceType"), out var device) ? device : KMTronicDeviceType.W2CR,
                Host = Text(obj, "HostName") ?? "",
                Port = Int(obj, "PortNumber", 80),
                UserName = NullIfEmpty(Text(obj, "UserName")),
                Password = Text(obj, "Password")
            };

            foreach (var contact in obj.Element("RelayContactCollection")?.Elements("RelayContact") ?? Enumerable.Empty<XElement>())
            {
                response.Relays.Add(new RelayContactConfig
                {
                    Number = Int(contact, "RelayNumber", 0),
                    Behavior = Enum.TryParse<KMTronicRelayContactBehavior>(Text(contact, "Behavior"), out var behavior) ? behavior : KMTronicRelayContactBehavior.RelayContactIsTimed,
                    Seconds = Int(contact, "Time", 0)
                });
            }

            return response;
        }

        // ------------------------------------------------------------------ helpers

        private static string? Text(XElement parent, string name)
        {
            return parent.Element(name)?.Value;
        }

        private static string? NullIfEmpty(string? value)
        {
            return string.IsNullOrEmpty(value) ? null : value;
        }

        /// <summary>"$dont care" and empty both matched anything in the original program.</summary>
        private static string? Any(string? value)
        {
            return string.IsNullOrWhiteSpace(value) || value == DontCare ? null : value;
        }

        private static bool Bool(XElement parent, string name, bool fallback)
        {
            return bool.TryParse(Text(parent, name), out var value) ? value : fallback;
        }

        private static int Int(XElement parent, string name, int fallback)
        {
            return int.TryParse(Text(parent, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
        }

        private static DateTime Date(XElement parent, string name)
        {
            var text = Text(parent, name);
            return string.IsNullOrEmpty(text) ? default : XmlConvert.ToDateTime(text, XmlDateTimeSerializationMode.Unspecified);
        }
    }
}
