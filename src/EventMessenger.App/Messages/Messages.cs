using System.Security;
using CommunityToolkit.Mvvm.Messaging.Messages;

namespace EventMessenger.Messages
{
    /// <summary>
    /// A message from LSM as it arrived on the pipe: the semicolon-separated argument string of event_cmd.exe.
    /// </summary>
    public sealed class PipeServerMessage : ValueChangedMessage<string>
    {
        public PipeServerMessage(string value) : base(value)
        {
        }
    }

    /// <summary>
    /// The SMTP password typed in the settings dialog (kept as SecureString on its way from the view to the view model).
    /// </summary>
    public sealed class SmtpPasswordMessage : ValueChangedMessage<SecureString>
    {
        public SmtpPasswordMessage(SecureString value) : base(value)
        {
        }
    }
}
