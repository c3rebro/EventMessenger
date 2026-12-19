using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using Telegram.Bot.Args;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using Telegram.Bot.Types;
using Telegram.Bot;

using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Net;
using System.Net.Http;
using System.Xml.Serialization;

using Telegram.Bot;
using Telegram.Bot.Args;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Requests.Abstractions;
using Telegram.Bot.Types.InlineQueryResults;
using Telegram.Bot.Types.ReplyMarkups;
using EventMessenger.Model.ResponseObjects;

namespace EventMessenger.Service
{
    public class TelegramBotService
    {
        private ResourceLoader resMan;

        public TelegramBotService()
        {
        }

        public TelegramBotService(string token)
        {
            resMan = new ResourceLoader();
            TelegramUsers = new ObservableCollection<TelegramUser>();
            Token = token;
        }

        public TelegramBotService(TelegramBotObjectModel telegramBotObjectModel)
        {
            resMan = new ResourceLoader();
            TelegramUsers = telegramBotObjectModel.TelegramUsers;
            Token = telegramBotObjectModel.Token;
        }

        /// <summary>
        /// 
        /// </summary>
        public TelegramBotClient Bot
        {
            get; set;
        }

        public string Token
        {
            get; private set;
        }


        /// <summary>
        /// 
        /// </summary>
        public ObservableCollection<TelegramUser> TelegramUsers
        {
            get; set;
        }


        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        public async Task<User> CreateBot()
        {
            try
            {

                User me = null;

                if (Bot == null)
                {
                    Bot = new TelegramBotClient(Token);
                }

                while (Bot?.IsReceiving == true)
                    continue;

                Bot.OnCallbackQuery += BotOnCallbackQueryReceived;
                Bot.OnMessage += BotOnMessageReceived;
                Bot.OnMessageEdited += BotOnMessageReceived;
                Bot.OnInlineQuery += BotOnInlineQueryReceived;
                Bot.OnInlineResultChosen += BotOnChosenInlineResultReceived;
                Bot.OnReceiveError += BotOnReceiveError;

                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

                Bot.StartReceiving();

                me = await Bot.GetMeAsync();
#if DEBUG
                Trace.WriteLine(me.Username);
#endif
                


                if (me != null)
                {
                    //BotName = me.Username;
                    return me;
                }

                return new User();

            }

            catch (Exception e)
            {
                LogWriter.CreateLogEntry(string.Format("{0};{1};{2}", DateTime.Now, e.Message, e.InnerException != null ? e.InnerException.InnerException.Message : ""));

                throw e;
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        public User GetBot()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            return Bot != null ? Bot.GetMeAsync().Result : new User();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        public void StopBot()
        {
            if (Bot != null)
                Bot.StopReceiving();
        }


        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        public void StartBot()
        {
            if (Bot != null)
                Bot.StartReceiving();
        }

        private void BotOnReceiveError(object sender, ReceiveErrorEventArgs receiveErrorEventArgs)
        {
            LogWriter.CreateLogEntry(string.Format("Telegram receive error: {0}; {1}",
                                                   receiveErrorEventArgs.ApiRequestException?.Message,
                                                   receiveErrorEventArgs.ApiRequestException?.InnerException?.Message));

            // this used to be DeleteWebhookAsync(true).Wait() right here: it froze the window and, when Telegram rejected the token or
            // the network was down, the exception it threw ended the whole program
            var client = sender as TelegramBotClient;
            if (client != null)
                _ = DeleteWebhookQuietly(client);
        }

        private static async Task DeleteWebhookQuietly(TelegramBotClient client)
        {
            try
            {
                await Task.Run(() => client.DeleteWebhookAsync(true)).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                LogWriter.CreateLogEntry("Telegram: the webhook could not be reset: " + e.Message);
            }
        }

        private void BotOnChosenInlineResultReceived(object sender, ChosenInlineResultEventArgs chosenInlineResultEventArgs)
        {
            Trace.WriteLine("Received choosen inline result: {chosenInlineResultEventArgs.ChosenInlineResult.ResultId}");
        }

        private async void BotOnInlineQueryReceived(object sender, InlineQueryEventArgs inlineQueryEventArgs)
        {
            await Bot.AnswerInlineQueryAsync(inlineQueryEventArgs.InlineQuery.Id, null, isPersonal: true, cacheTime: 0);
        }

        private async void BotOnMessageReceived(object sender, MessageEventArgs messageEventArgs)
        {
            var message = messageEventArgs.Message;

            if (TelegramUsers.Count == 0)
            {
                TelegramUsers.Add(new TelegramUser(TelegramUserStatus.UserIsAdmin, message.Chat.Id));

                await Bot.SendTextMessageAsync(TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.chatID).Single()
                                               , string.Format(resMan.getResource("telegramBotMessageWelcomeAdmin"), message.Chat.Id + ";" + message.Chat.FirstName));
            }

            else if (TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.chatID == message.Chat.Id).Single())
            {
                await Bot.SendTextMessageAsync(TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.chatID).Single()
                                               , string.Format(resMan.getResource("telegramBotMessageWelcomeBackAdmin"), message.Chat.Id + ";" + message.Chat.FirstName));

            }

            else if (!
                    (TelegramUsers.Contains(new TelegramUser(TelegramUserStatus.UserIsNotRegistered, message.Chat.Id))
                     || TelegramUsers.Contains(new TelegramUser(TelegramUserStatus.UserIsRegistered, message.Chat.Id))
                     || TelegramUsers.Contains(new TelegramUser(TelegramUserStatus.UserIsAdmin, message.Chat.Id))))
            {
                TelegramUsers.Add(new TelegramUser(TelegramUserStatus.UserIsNotRegistered, message.Chat.Id));

                InlineKeyboardButton userAddButton = new InlineKeyboardButton();
                userAddButton.Text = resMan.getResource("telegramBotButtonAddUser");

                InlineKeyboardButton userBlockButton = new InlineKeyboardButton();
                userBlockButton.Text = resMan.getResource("telegramBotButtonBlockUser");

                var keyboard = new InlineKeyboardMarkup(new[]
                                                        {
                                                            new[] // first row
				                                        	{
                                                                userAddButton,
                                                                userBlockButton,
                                                            }
                                                        });

                await Bot.SendTextMessageAsync(
                    TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Select(x => x.chatID).Single()
                    , string.Format(resMan.getResource("telegramBotMessageNewUserFound"), message.Chat.Id + ";" + message.Chat.FirstName),
                    replyMarkup: keyboard);

                await Bot.SendTextMessageAsync(
                    TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsNotRegistered).Select(x => x.chatID).Single(),
                    resMan.getResource("telegramBotMessageWaitForAdministrator"));

            }
            else
            {

            }

            if (message == null || message.Type != MessageType.Text) return;

            if (message.Text.StartsWith("/inline")) // send inline keyboard
            {
                await Bot.SendChatActionAsync(message.Chat.Id, ChatAction.Typing);



                await Task.Delay(500); // simulate longer running task

                // await Bot.SendTextMessageAsync(message.Chat.Id, "Choose", replyMarkup: keyboard);
            }
            else if (message.Text.StartsWith("/keyboard")) // send custom keyboard
            {
                var keyboard = new ReplyKeyboardMarkup(new[]
                                                       {
                                                           new [] // first row
				                                       	{
                                                               new KeyboardButton("1.1"),
                                                               new KeyboardButton("1.2"),
                                                           },
                                                           new [] // last row
				                                       	{
                                                               new KeyboardButton("2.1"),
                                                               new KeyboardButton("2.2"),
                                                           }
                                                       });

                await Bot.SendTextMessageAsync(message.Chat.Id, "Choose",
                                               replyMarkup: keyboard);
            }
            else if (message.Text.StartsWith("/photo")) // send a photo
            {
                await Bot.SendChatActionAsync(message.Chat.Id, ChatAction.UploadPhoto);

                const string file = @"<FilePath>";

                var fileName = file.Split('\\').Last();

                using (var fileStream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    //var fts = new FileToSend(fileName, fileStream);

                    //await Bot.SendPhotoAsync(message.Chat.Id, fts, "Nice Picture");
                }
            }
            else if (message.Text.StartsWith("/request")) // request location or contact
            {
                var keyboard = new ReplyKeyboardMarkup(new[]
                                                       {
                                                           new KeyboardButton("Location")
                                                           {
                                                               RequestLocation = true
                                                           },
                                                           new KeyboardButton("Contact")
                                                           {
                                                               RequestContact = true
                                                           },
                                                       });

                await Bot.SendTextMessageAsync(message.Chat.Id, "Who or Where are you?", replyMarkup: keyboard);
            }
            else
            {

            }
        }

        private async void BotOnCallbackQueryReceived(object sender, CallbackQueryEventArgs callbackQueryEventArgs)
        {

            switch (callbackQueryEventArgs.CallbackQuery.Data)
            {
                case "userAdd":

                    await Bot.AnswerCallbackQueryAsync(
                        callbackQueryEventArgs.CallbackQuery.Id,
                        string.Format("Received {0}", callbackQueryEventArgs.CallbackQuery.Data)
                    );

                    long offlineUserID = TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsNotRegistered).Single().chatID;

                    TelegramUsers.Remove(TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsNotRegistered).Single());

                    TelegramUsers.Add(new TelegramUser(TelegramUserStatus.UserIsRegistered, offlineUserID));

                    break;
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="message"></param>
        public async Task SendTextMessageToChat(string message)
        {
            await Bot.SendTextMessageAsync(TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsAdmin).Single().chatID, message);

            foreach (TelegramUser tUser in TelegramUsers.Where(x => x.UserStatus == TelegramUserStatus.UserIsRegistered))
            {
                await Bot.SendTextMessageAsync(tUser.chatID, message);
            }

        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="_chatID"></param>
        /// <param name="message"></param>
        /// <returns></returns>
        public async Task SendTextMessageToChat(long _chatID, string message)
        {
            await Bot.SendTextMessageAsync(_chatID, message);
        }

    }
}
