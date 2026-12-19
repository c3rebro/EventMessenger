/*
 * Created by SharpDevelop.
 * Date: 31.07.2017
 * Time: 21:24
 *
 */
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Xml.Serialization;

namespace EventMessenger.Model.ResponseObjects
{
    /// <summary>
    /// The editing model of a Telegram response: which bot sends and what it says. The bot itself (token, users) is part of the
    /// configuration (<c>AppConfig.Bots</c>, managed by <c>ConfigService</c> and the Telegram sessions); this class only names it.
    /// </summary>
    public class TelegramBotObjectModel
    {
        public TelegramBotObjectModel()
        {
            MessageToSend = "";
            BotName = "";
        }

        /// <summary>Legacy database.xml only (see <see cref="Token"/>): the tests build old-style models with it.</summary>
        public TelegramBotObjectModel(string token) : this()
        {
            Token = token;
        }

        /// <summary>Text with $placeholders; empty = the built-in default text for the event type.</summary>
        public string MessageToSend { get; set; }

        /// <summary>The bot in the configuration that sends the message.</summary>
        [XmlIgnore]
        public Guid BotId { get; set; }

        /// <summary>The name of the bot as shown in the lists.</summary>
        public string BotName { get; set; }

        // ---- the two properties below exist only so that the XML database of the ORIGINAL program can still be deserialized into
        // ---- these models (the characterization tests do that to compare the legacy behaviour with the new import). Nothing in the
        // ---- program reads them: the importer reads the XML itself and the bots live in the configuration.

        /// <summary>Legacy database.xml only.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string Token { get; set; } = "";

        /// <summary>Legacy database.xml only.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ObservableCollection<TelegramUser> TelegramUsers { get; set; }
    }
}
