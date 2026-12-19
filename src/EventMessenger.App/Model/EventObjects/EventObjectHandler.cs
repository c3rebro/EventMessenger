/*
 * Created by SharpDevelop.
 * Date: 19.02.2017
 * Time: 21:22
 * 
 */
using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;
using EventMessenger.Service;


using Hardcodet.Wpf.TaskbarNotification;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Xml.Serialization;

namespace EventMessenger.EventObjects
{
    /// <summary>
    /// Contains 'dynamic' events as well as manually created 'static' events and handles the list of Responses.
    /// </summary>
    /// <remarks>EventObjectHandler creates and destroys events that occur from outside (lsm software) through pipeserver
    /// and static "eventobjects" that are created manually through Editor. It compares if
    /// a static event fits a "live" event from pipeserver and fires each response object in the list of responses.
    /// </remarks>
    [XmlRootAttribute("EventsNode", IsNullable = true)]
    public class EventObjectHandler
	{
		#region fields and properties

		private EventObjectModel dynamicEventObject; // temporary event from pipeserver
		private readonly List<ResponseObjectModel> responseQueue; // temporary list of all responses to execute after pipe message
		private readonly ResponseService responses;
		private string[] msgFromPipe;


		private TaskbarIcon tb;
		private Version Version = Assembly.GetExecutingAssembly().GetName().Version;
		
		public string ManifestVersion { get; set; }

			/// <summary>
			/// the user-created 'static' events the engine reacts to (kept in sync with the grid by the main view model)
			/// </summary>
			public RuleSet Rules { get; } = new RuleSet();
		
		#endregion

		#region constructors

		/// <summary>
		/// </summary>
		/// <param name="responseService">runs the responses of the rules that fire</param>
		public EventObjectHandler(ResponseService responseService)
		{
			ManifestVersion = string.Format("{0}.{1}.{2}", Version.Major, Version.Minor, Version.Build);

			responseQueue = new List<ResponseObjectModel>();
			responses = responseService;

			tb = Application.Current?.TryFindResource("TrayNotifyIcon") as TaskbarIcon;      // none without a window (tests): no balloons then
		}

        #endregion

        #region methods

        /// <summary>
        /// Processes one message of LSM (or of WNGetStatCMD): the command line event_cmd.exe received, i.e. the fields
        /// <c>version;eventId;date;wnAddr;serNumb;param1;param2;param3;saName;lockName;transName;</c> separated by ';'.
        /// </summary>
        /// <remarks>
        /// Called by the <c>LsmEventDispatcher</c> strictly one message after the other, which is what makes the single
        /// in-flight event (<c>dynamicEventObject</c>, <c>responseQueue</c>, <c>msgFromPipe</c>) safe. Never throws.
        /// </remarks>
        public Task HandleAsync(string message)
        {
            try
            {
                string[] cmdLineArgs = message.Split(';');
                msgFromPipe = cmdLineArgs;

                var builtEvent = BuildDynamicEvent(cmdLineArgs);

                if (builtEvent == null)
                {
                    LogWriter.CreateLogEntry(string.Format("Ignored a message with an unknown event id: {0}", Shorten(message)));
                    return Task.CompletedTask;
                }

                dynamicEventObject = builtEvent;

                // the one line that answers "did LSM deliver?" on a server; no names, only the kind of event and the number of rules it fires
                LogWriter.CreateLogEntry(string.Format("LSM event {0} received, {1} matching rule(s)", builtEvent.Type,
                                                       Rules.Snapshot().Sum(rule => CountMatches(rule, builtEvent))));

                FireResponses();
            }
            catch (Exception e)
            {
                LogWriter.CreateLogEntry(string.Format("Unable to Parse Message: {0}; {1}; {2}; message: {3}", DateTime.Now, e.Message,
                                                       e.InnerException != null ? e.InnerException.Message : "", Shorten(message)));
            }
            return Task.CompletedTask;
        }

        // a message that could not be understood is worth keeping in the log (that is how a new message format shows up), but not endlessly long
        private static string Shorten(string message)
        {
            var oneLine = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return oneLine.Length <= 300 ? oneLine : oneLine.Substring(0, 300) + "...";
        }
		
        /// <summary>
        /// Translates the semicolon-separated fields of an LSM message into a 'dynamic' event object.
        /// Returns null when the event id is not known.
        /// </summary>
        /// <remarks>Moved unchanged out of the message handler lambda so it can be tested without WPF.</remarks>
        internal static EventObjectModel BuildDynamicEvent(string[] cmdLineArgs)
        {
								    switch (Enum.GetName(typeof(EventType), Convert.ToInt32(cmdLineArgs[1])))
								    {
									    case "GenericPipeEvent":
                                            return new EventObjectModel("GenericPipeEvent", "GenericPipeEvent", cmdLineArgs);

                                        case "UnlockingEvent":
										    return new EventObjectModel(null,
										                                                Enum.GetName(typeof(EventType),
										                                                            Convert.ToInt32(cmdLineArgs[1])),
										                                                cmdLineArgs[8],
										                                                string.IsNullOrWhiteSpace(cmdLineArgs[10].Replace("/",string.Empty).Replace("\"",string.Empty)) ?
										                                                string.Format("G1 TID: {0}",cmdLineArgs[6]) :
										                                                cmdLineArgs[10].Remove(
										                                          	    (cmdLineArgs[10].IndexOf('/') >= 0 ? cmdLineArgs[10].IndexOf('/') : 0),
										                                          	    (cmdLineArgs[10].Length - (cmdLineArgs[10].IndexOf('/') >= 0 ? cmdLineArgs[10].IndexOf('/') : cmdLineArgs[10].Length))),
										                                          
										                                                cmdLineArgs[9].Remove(
										                                          	    (cmdLineArgs[9].IndexOf('/') >= 0 ? cmdLineArgs[9].IndexOf('/') : 0),
										                                          	    (cmdLineArgs[9].Length - (cmdLineArgs[9].IndexOf('/') >= 0 ? cmdLineArgs[9].IndexOf('/') : cmdLineArgs[9].Length))),
										                                          
										                                                Convert.ToInt32(cmdLineArgs[5]),
										                                          
										                                                string.IsNullOrWhiteSpace(cmdLineArgs[10].Replace("/",string.Empty).Replace("\"",string.Empty)) ?
										                                                string.Format("G1 TID: {0}",cmdLineArgs[6]) :
										                                                cmdLineArgs[10].Remove(0,cmdLineArgs[10].IndexOf('/') >= 0 ? cmdLineArgs[10].IndexOf('/') : 0),
										                                                cmdLineArgs[9].Remove(0,cmdLineArgs[9].IndexOf('/') >= 0 ? cmdLineArgs[9].IndexOf('/') : 0),

                                                                                        Enum.GetName(typeof(AccessType), Convert.ToInt32(cmdLineArgs[7])));



										
									    case "InputEvent":
										
										    string inputNum;
										    string edgeType;
										
										    if(cmdLineArgs[7] != "0")
										    {
											    inputNum = Enum.GetName(typeof(InputsByName),InputsByName.Input3);
											    edgeType = Enum.GetName(typeof(InputEdgeTriggerType), Convert.ToInt32(cmdLineArgs[7]));
											
										    }

										
										    else if(cmdLineArgs[6] != "0")
										    {
											    inputNum = Enum.GetName(typeof(InputsByName),InputsByName.Input2);
											    edgeType = Enum.GetName(typeof(InputEdgeTriggerType), Convert.ToInt32(cmdLineArgs[6]));
										    }

										
										    else
										    {
											    inputNum = Enum.GetName(typeof(InputsByName),InputsByName.Input1);
											    edgeType = Enum.GetName(typeof(InputEdgeTriggerType), Convert.ToInt32(cmdLineArgs[5]));
										    }

										
										
										    return new EventObjectModel(null,
										                                                Enum.GetName(typeof(EventType), Convert.ToInt32(cmdLineArgs[1])),
										                                                cmdLineArgs[3],
										                                                inputNum,
										                                                edgeType);
										
										
									    case "DoorHasBeenOpened":
									    case "DoorStaysOpenTooLong":
									    case "DoorHasBeenClosed":
									    case "DoorHasBeenLocked":
									    case "DoorHasBeenSecured":
									    case "DoorHasBeenManipulated":
									    case "DoorSensorError":
									    case "DoorHasBeenClosedAfterTooLongOpened":
										
										    return new EventObjectModel( null,
										                                                Enum.GetName(typeof(EventType), Convert.ToInt32(cmdLineArgs[1])),
										                                                cmdLineArgs[8],
										                                                cmdLineArgs[9].Remove(
										                                          	    (cmdLineArgs[9].IndexOf('/') >= 0 ? cmdLineArgs[9].IndexOf('/') : 0),
										                                          	    (cmdLineArgs[9].Length - (cmdLineArgs[9].IndexOf('/') >= 0 ? cmdLineArgs[9].IndexOf('/') : cmdLineArgs[9].Length))),
										                                          
										                                                Convert.ToInt32(cmdLineArgs[5]),
										                                          
										                                                cmdLineArgs[9].Remove(0,cmdLineArgs[9].IndexOf('/') >= 0 ? cmdLineArgs[9].IndexOf('/') : 0));
										
										

										
								    }
            return null;
        }

        /// <summary>
        /// Compares a 'dynamic' event (from LSM) with one user-defined 'static' event and returns how many times the
        /// static event's responses have to be queued (0 = no match).
        /// </summary>
        /// <remarks>Moved unchanged out of EventComparer so it can be tested without WPF. Note the existing behaviour:
        /// UnlockingEvent and DoorMonitoringEvent count once per matching lock model of the static event.</remarks>
        internal static int CountMatches(EventObjectModel staticEventObject, EventObjectModel dynamicEventObject)
        {
            int matches = 0;

            if(!staticEventObject.IsEnabled)
                return 0;

            //TODO: consider using enums instead
            if(staticEventObject.Type == "UnlockingEvent")
            {
                if(dynamicEventObject.Type == staticEventObject.Type)
                {
                    //overwrite 'dynamic' event fields with fields from 'static' events if $dontcare flag is set
                    var TransponderNameCopy = staticEventObject.TransponderModel.TransponderName == "$dont care" ? staticEventObject.TransponderModel.TransponderName : dynamicEventObject.TransponderModel.TransponderName;
                    var TransponderPHICopy = staticEventObject.TransponderModel.TransponderPHI == "$dont care" ? staticEventObject.TransponderModel.TransponderPHI : dynamicEventObject.TransponderModel.TransponderPHI;

                    foreach(LockModel lm in staticEventObject.TransponderModel.LockModels)
                    {
                        var LockNameCopy = lm.LockName == "$dont care" ? lm.LockName : dynamicEventObject.TransponderModel.LockModels[0].LockName;
                        var LockPHICopy = lm.LockPHI =="$dont care" ? lm.LockPHI : dynamicEventObject.TransponderModel.LockModels[0].LockPHI;

                        var tempDynamicEventObject = new EventObjectModel(null,
                                                                          "UnlockingEvent",
                                                                          null,
                                                                          TransponderNameCopy,
                                                                          LockNameCopy,
                                                                          0,
                                                                          TransponderPHICopy,
                                                                          LockPHICopy,

                                                                          staticEventObject.TransponderModel.SelectedTransponderTriggerType == "TriggerBoth" ?
                                                                          "TriggerBoth" :
                                                                          dynamicEventObject.TransponderModel.SelectedTransponderTriggerType);

                        if(staticEventObject.Equals(tempDynamicEventObject))
                            matches++;
                    }
                }
            }

            else if(staticEventObject.Type == "InputEvent")
            {
                if(dynamicEventObject.Type == staticEventObject.Type)
                {
                    if(staticEventObject.Equals(dynamicEventObject))
                        matches++;
                }
            }

            else if(staticEventObject.Type == "DoorMonitoringEvent")
            {
                if(Enum.IsDefined(typeof(DoorMonEventType),dynamicEventObject.Type))
                {
                    foreach(LockModel lm in staticEventObject.TransponderModel.LockModels)
                    {
                        var LockNameCopy = lm.LockName == "$dont care" ? lm.LockName : dynamicEventObject.TransponderModel.LockModels[0].LockName;
                        var LockPHICopy = lm.LockPHI =="$dont care" ? lm.LockPHI : dynamicEventObject.TransponderModel.LockModels[0].LockPHI;

                        var tempDynamicEventObject = new EventObjectModel(null,dynamicEventObject.TransponderModel.LockModels[0].DoorMonitoringTrigger[0],null,LockNameCopy,0,LockPHICopy);

                        if(staticEventObject.Equals(tempDynamicEventObject))
                            matches++;
                    }
                }
            }

            else if (staticEventObject.Type == "GenericPipeEvent")
            {
                if (dynamicEventObject.Type == staticEventObject.Type)
                    matches++;
            }

            return matches;
        }

        private void ShowEventBalloon(ResourceLoader resMan, string eventType)
        {
            if(tb == null)
                return;

            switch(eventType)
            {
                case "UnlockingEvent":
                    tb.ShowBalloonTip(resMan.getResource("taskBarIconBalloonHeaderNewUnlockingEvent"), resMan.getResource("taskBarIconBalloonMessageNewUnlockingEvent"), BalloonIcon.Info);
                    break;

                case "InputEvent":
                    tb.ShowBalloonTip(resMan.getResource("taskBarIconBalloonHeaderNewInputEvent"), resMan.getResource("taskBarIconBalloonMessageNewInputEvent"), BalloonIcon.Info);
                    break;

                case "DoorMonitoringEvent":
                    tb.ShowBalloonTip(resMan.getResource("taskBarIconBalloonHeaderNewDoorMonitoringEvent"), resMan.getResource("taskBarIconBalloonMessageNewDoorMonitoringEvent"), BalloonIcon.Info);
                    break;

                case "GenericPipeEvent":
                    tb.ShowBalloonTip("GeneralPipeMsg", "GeneralPipeMsg", BalloonIcon.Info);
                    break;
            }
        }


        /// <summary>
        /// Replaces the $placeholders of a message template (Telegram text, e-mail subject and body, argument of a program) with the
        /// values of the 'dynamic' event. One renderer for all of them; the rules are in <see cref="Responses.MessageTemplate"/>.
        /// </summary>
        internal static string RenderMessage(string template, EventObjectModel dynamicEventObject, string[] msgFromPipe, DateTime now, Func<string, string> getResource)
        {
            return Responses.MessageTemplate.Render(template, EventTemplateValues.Create(dynamicEventObject, msgFromPipe, now, getResource));
        }

        /// <summary>Whether a response may run now: it is enabled and, if it has a schedule, inside one of its time windows.</summary>
        internal static bool IsDue(ResponseObjectModel response, DateTime now)
        {
            if (!response.IsEnabled)
                return false;

            if (!response.HasSchedule)
                return true;

            // a schedule without any window never runs
            return response.Scheduler != null && response.Scheduler.Schedule.Count > 0 && response.Scheduler.IsOnTime(now);
        }

        /// <summary>
        /// Compares the 'dynamic' event (from LSM) with all 'static' events of the user and hands the responses of every rule that fits to
        /// the <see cref="ResponseService"/>, which runs them away from this thread.
        /// </summary>
        private void FireResponses()
        {
            var now = DateTime.Now;

            using (var resMan = new ResourceLoader())
            {
                foreach (EventObjectModel staticEventObject in Rules.Snapshot())
                {
                    int matchCount = CountMatches(staticEventObject, dynamicEventObject);

                    for (int match = 0; match < matchCount; match++)
                    {
                        staticEventObject.LastSeenDataGridRowContent = now.ToString();
                        ShowEventBalloon(resMan, staticEventObject.Type);

                        foreach (ResponseObjectModel response in staticEventObject.ResponseCollection)
                            responseQueue.Add(response);
                    }

                    // every response is judged by itself (the old code carried a "may not run" over to the responses after it)
                    foreach (ResponseObjectModel response in responseQueue)
                    {
                        if (!IsDue(response, now))
                            continue;

                        var ruleType = staticEventObject.Type;
                        responses.Dispatch(response, new EventContext(
                            template => RenderMessage(template, dynamicEventObject, msgFromPipe, now, resMan.getResource),
                            () => DefaultMessage(ruleType, dynamicEventObject, now, resMan.getResource)));
                    }

                    responseQueue.Clear();
                }
            }

            dynamicEventObject = null;
        }

        /// <summary>
        /// The built-in text (Telegram and e-mail) for a rule without a message template of its own, or null when there is none for this type of rule.
        /// </summary>
        /// <remarks>Moved unchanged out of EventComparer so it can be tested without WPF.</remarks>
        internal static string DefaultMessage(string ruleType, EventObjectModel dynamicEventObject, DateTime now, Func<string, string> getResource)
        {
            switch (ruleType)
            {
                case "UnlockingEvent":
                    return string.Format(getResource("defaultMessageTelegramMessageUnlockingEventMessage"),
                                         dynamicEventObject.TransponderModel.TransponderName,
                                         dynamicEventObject.TransponderModel.TransponderPHI,
                                         dynamicEventObject.TransponderModel.LockModels[0].LockName,
                                         dynamicEventObject.TransponderModel.LockModels[0].LockPHI,
                                         now, getResource(string.Format("ENUM.{0}", dynamicEventObject.TransponderModel.SelectedTransponderTriggerType)));

                case "DoorMonitoringEvent":
                    return string.Format(getResource("defaultMessageTelegramMessageDoorMonitoringMessage"),
                                         dynamicEventObject.TransponderModel.LockModels[0].LockName,
                                         dynamicEventObject.TransponderModel.LockModels[0].LockPHI,
                                         now, getResource(string.Format("ENUM.{0}", dynamicEventObject.Type)));

                case "InputEvent":
                    return string.Format(getResource("defaultMessageTelegramMessageInputEventMessage"),
                                         getResource(string.Format("ENUM.{0}", dynamicEventObject.InputModel.InputName)),
                                         getResource(string.Format("ENUM.{0}", dynamicEventObject.InputModel.InputTriggerType)),
                                         dynamicEventObject.InputModel.Address,
                                         now, getResource(string.Format("ENUM.{0}", dynamicEventObject.Type)));

                default:
                    return null;
            }
        }


        #endregion
    }
}
