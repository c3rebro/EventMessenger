/*
 * Created by SharpDevelop.
 * Date: 04.03.2017
 * Time: 21:13
 *
 */
using System.Net;
using System.Xml.Serialization;

namespace EventMessenger.Model.ResponseObjects
{
	/// <summary>
	/// The editing model of an e-mail response: what the dialogs bind to. Sending is done by <c>EmailSender</c> (Core) from a
	/// <c>EmailResponseConfig</c> that <c>ConfigMapper.ToEmailConfig</c> makes of this model for every event; nothing here sends,
	/// and nothing here is changed by an event (the old code overwrote <see cref="MessageBody"/> with the first rendered text and
	/// then with null, so the user's template was gone after the first mail).
	/// </summary>
	public class EMailResponseObjectModel
	{
		/// <summary>One address or several separated by ';', each as <c>info@example.org</c> or <c>Name &lt;info@example.org&gt;</c>.</summary>
		public string FromAddress { get; set; }

		/// <summary>Several recipients are separated by ';'.</summary>
		public string ToAddress { get; set; }

		/// <summary>May contain $placeholders.</summary>
		public string Subject { get; set; }

		/// <summary>The template of the text, with $placeholders; empty = the built-in text for the type of event.</summary>
		public string MessageBody { get; set; }

		public string SMTPServerName { get; set; }

		public int PortNumber { get; set; }

		public bool IsSSLEnabled { get; set; }

		public bool UseDefaultCredentials { get; set; }

		public string UserName
		{
			get { return SMTPCredentials?.UserName; }
			set
			{
				if (SMTPCredentials != null)
					SMTPCredentials.UserName = value;
				else
					SMTPCredentials = new NetworkCredential { UserName = value };
			}
		}

		[XmlIgnore]
		public NetworkCredential SMTPCredentials { get; set; }
	}
}
