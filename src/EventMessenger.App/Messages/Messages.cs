using System.Security;
using CommunityToolkit.Mvvm.Messaging.Messages;

namespace EventMessenger.Messages
{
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
