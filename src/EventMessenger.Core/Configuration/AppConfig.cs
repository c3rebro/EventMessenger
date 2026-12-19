using System.Text.Json.Serialization;

namespace EventMessenger.Configuration
{
    /// <summary>The whole user configuration as it is stored in config.json.</summary>
    public sealed class AppConfig
    {
        public int SchemaVersion { get; set; } = ConfigStore.CurrentSchemaVersion;

        public AppSettings Settings { get; set; } = new();

        /// <summary>Telegram bots. Responses refer to a bot by id; the registered users belong to the bot.</summary>
        public List<BotConfig> Bots { get; set; } = new();

        /// <summary>The user-defined rules: "when this LSM event happens, run these responses".</summary>
        public List<EventRuleConfig> Events { get; set; } = new();
    }

    public sealed class AppSettings
    {
        /// <summary>"english" or "german".</summary>
        public string Language { get; set; } = "english";

        /// <summary>
        /// false (default): only the Windows account that runs EventMessenger (and the system account) can hand events to it through
        /// the pipe - that is the account LSM starts event_cmd.exe in when both run side by side. true: every local user may, which
        /// is needed when LSM runs under another account and lets that account trigger responses (messages, relays).
        /// </summary>
        public bool PipeAllowAllUsers { get; set; }

        /// <summary>
        /// false (default): responses that start a program do not run (they are logged as skipped). Starting programs from events is
        /// the most powerful thing this program can do, so it has to be switched on deliberately.
        /// </summary>
        public bool AllowRunApp { get; set; }

        /// <summary>
        /// true once the user installed the connector (event_cmd.exe) from within this program. From then on an update of the program
        /// that brings a newer connector installs it too; a connector the user never installed or has removed is never touched.
        /// </summary>
        public bool ConnectorManaged { get; set; }

        /// <summary>The one-time hint that the connector is not installed yet was shown.</summary>
        public bool ConnectorHintShown { get; set; }
    }

    // ------------------------------------------------------------------ Telegram bots

    public enum BotUserStatus
    {
        /// <summary>wrote to the bot, waiting for the administrator's decision</summary>
        Pending,
        Registered,
        Admin,
        Banned
    }

    public sealed class BotUserConfig
    {
        public long ChatId { get; set; }

        public BotUserStatus Status { get; set; }

        /// <summary>The name Telegram showed when the user first wrote to the bot (for the user list; null for users of the old database).</summary>
        public string? Name { get; set; }

        /// <summary>Telegram refused a message to this user (blocked the bot). Cleared as soon as the user writes to the bot again.</summary>
        public bool Unreachable { get; set; }
    }

    public sealed class BotConfig
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public string Name { get; set; } = "";

        /// <summary>The bot token from @BotFather. Stored protected (DPAPI), never as plain text.</summary>
        public Secret Token { get; set; }

        public List<BotUserConfig> Users { get; set; } = new();
    }

    // ------------------------------------------------------------------ event rules

    public enum EventKind
    {
        /// <summary>a transponder was used on a lock</summary>
        Unlocking,
        /// <summary>door opened/closed/locked/... (door monitoring)</summary>
        DoorMonitoring,
        /// <summary>an input of a LockNode/router changed</summary>
        Input,
        /// <summary>free-form message (event id 0), e.g. LockNode statistics from WNGetStatCMD</summary>
        GenericPipe
    }

    public enum AccessFilter
    {
        Granted,
        Denied,
        Both
    }

    public sealed class EventRuleConfig
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public string Name { get; set; } = "";

        public string Description { get; set; } = "";

        public bool Enabled { get; set; } = true;

        public EventKind Kind { get; set; }

        /// <summary>Unlocking events only.</summary>
        public TransponderFilterConfig? Transponder { get; set; }

        /// <summary>Unlocking and door monitoring events. An empty list matches no lock.</summary>
        public List<LockFilterConfig> Locks { get; set; } = new();

        /// <summary>Input events only.</summary>
        public InputFilterConfig? Input { get; set; }

        public List<ResponseConfig> Responses { get; set; } = new();
    }

    /// <summary>Which transponder triggers the rule. A null name/phi means "any" (formerly "$dont care").</summary>
    public sealed class TransponderFilterConfig
    {
        public string? Name { get; set; }

        public string? Phi { get; set; }

        public AccessFilter Access { get; set; } = AccessFilter.Both;
    }

    /// <summary>Which lock triggers the rule. A null name/phi means "any" (formerly "$dont care").</summary>
    public sealed class LockFilterConfig
    {
        public string? Name { get; set; }

        public string? Phi { get; set; }

        /// <summary>Door monitoring only: the event types (DoorHasBeenOpened, ...) this lock entry reacts to.</summary>
        public List<string> Triggers { get; set; } = new();
    }

    public sealed class InputFilterConfig
    {
        /// <summary>Input1, Input2 or Input3</summary>
        public string Input { get; set; } = "Input1";

        /// <summary>RisingEdge, FallingEdge or BothEdges</summary>
        public string Edge { get; set; } = "BothEdges";

        /// <summary>Address of the LockNode/router, e.g. 0x0026</summary>
        public string Address { get; set; } = "";
    }

    // ------------------------------------------------------------------ responses

    /// <summary>A time window in which a response may run, optionally repeating.</summary>
    public sealed class TimeWindowConfig
    {
        public DateTime Begin { get; set; }

        public DateTime End { get; set; }

        public ScheduleRepeatType Repeat { get; set; }
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(TelegramResponseConfig), "telegram")]
    [JsonDerivedType(typeof(EmailResponseConfig), "email")]
    [JsonDerivedType(typeof(KMTronicResponseConfig), "kmtronic")]
    [JsonDerivedType(typeof(RunAppResponseConfig), "runapp")]
    public abstract class ResponseConfig
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public string Name { get; set; } = "";

        public string Description { get; set; } = "";

        public bool Enabled { get; set; } = true;

        /// <summary>
        /// null = always. A list (even an empty one) restricts the response to these windows; an empty list never runs.
        /// </summary>
        public List<TimeWindowConfig>? Schedule { get; set; }
    }

    public sealed class TelegramResponseConfig : ResponseConfig
    {
        public Guid BotId { get; set; }

        /// <summary>Text with $placeholders; null/empty = the built-in default text for the event type.</summary>
        public string? MessageTemplate { get; set; }
    }

    public sealed class EmailResponseConfig : ResponseConfig
    {
        public string From { get; set; } = "";

        /// <summary>Several recipients are separated by ';'.</summary>
        public string To { get; set; } = "";

        public string Subject { get; set; } = "";

        /// <summary>Text with $placeholders; null/empty = the built-in default text for the event type.</summary>
        public string? Body { get; set; }

        public string SmtpServer { get; set; } = "";

        public int Port { get; set; } = 25;

        public bool UseSsl { get; set; }

        public bool UseDefaultCredentials { get; set; }

        public string? UserName { get; set; }

        public Secret Password { get; set; }
    }

    public sealed class RelayContactConfig
    {
        public int Number { get; set; }

        public KMTronicRelayContactBehavior Behavior { get; set; }

        /// <summary>Seconds a timed contact stays on.</summary>
        public int Seconds { get; set; }
    }

    public sealed class KMTronicResponseConfig : ResponseConfig
    {
        public KMTronicDeviceType DeviceType { get; set; }

        public string Host { get; set; } = "";

        public int Port { get; set; } = 80;

        public string? UserName { get; set; }

        public Secret Password { get; set; }

        public List<RelayContactConfig> Relays { get; set; } = new();
    }

    /// <summary>Starts a program when the rule fires.</summary>
    public sealed class RunAppResponseConfig : ResponseConfig
    {
        /// <summary>Full path of the program (a relative name is not accepted: it would depend on the working directory).</summary>
        public string ExePath { get; set; } = "";

        /// <summary>
        /// The arguments as one text, split like a Windows command line; every argument may contain $placeholders (replaced one
        /// argument at a time, so a value cannot add or change arguments).
        /// </summary>
        public string Arguments { get; set; } = "";

        /// <summary>Empty = the folder of the program.</summary>
        public string WorkingDirectory { get; set; } = "";

        /// <summary>The program is stopped (with everything it started) after this many seconds.</summary>
        public int TimeoutSeconds { get; set; } = 30;

        /// <summary>
        /// SHA-256 of the program as it was when the user approved it. Only exactly this file is started: a changed or replaced program
        /// has to be approved again.
        /// </summary>
        public string? ApprovedSha256 { get; set; }
    }
}
