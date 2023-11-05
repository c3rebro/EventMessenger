/*
 * Created by SharpDevelop.
 * Date: 31.07.2017
 * Time: 21:24
 * 
 */
using EventMessenger.Service;

using System;
using System.Collections.ObjectModel;
using System.Xml.Serialization;

using Telegram.Bot;

namespace EventMessenger.Model.ResponseObjects
{
    /// <summary>
    /// Description of TelegramMessageObjectModel.
    /// </summary>
    public class TelegramBotObjectModel
    {

        /// <summary>
        /// 
        /// </summary>
        public TelegramBotObjectModel()
        {
            MessageToSend = "";
            Token = "";
            BotName = "";
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="_token"></param>
        public TelegramBotObjectModel(string _token)
        {
            Token = _token;
        }

        /// <summary>
        /// 
        /// </summary>
        public string MessageToSend { get; set; }

        /// <summary>
        /// 
        /// </summary>
        [XmlIgnore]
        public TelegramBotClient Bot2Use
        {
            get; set;
        }


        /// <summary>
        /// 
        /// </summary>
        public string Token
        {
            get { return token; }
            set { token = value; }
        } private string token;

        /// <summary>
        /// 
        /// </summary>
        public ObservableCollection<TelegramUser> TelegramUsers { get; set;}

		/// <summary>
		/// 
		/// </summary>
		public string BotName { get; set; }
		
	}
}
