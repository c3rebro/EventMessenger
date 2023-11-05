/*
 * Created by SharpDevelop.
 * Date: 19.02.2017
 * Time: 21:22
 * 
 */
using EventMessenger._3rdParty;
using EventMessenger.EventObjects;
using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;

using GalaSoft.MvvmLight.Messaging;

using Hardcodet.Wpf.TaskbarNotification;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Xml.Serialization;

namespace EventMessenger.TaskObjects
{
    /// <summary>
    /// Contains 'dynamic' events as well as manually created 'static' events and handles the list of Responses.
    /// </summary>
    /// <remarks>EventObjectHandler creates and destroys events that occur from outside (lsm software) through pipeserver
    /// and static "eventobjects" that are created manually through Editor. It compares if
    /// a static event fits a "live" event from pipeserver and fires each response object in the list of responses.
    /// </remarks>
    [XmlRootAttribute("TasksNode", IsNullable = true)]
    public class TaskObjectHandler
	{
		#region fields and properties

		private TaskObjectHandler dynamicTaskObject; // temporary task from pipeserver
		private readonly List<ResponseObjectModel> responseQueue; // temporary list of all responses to execute after pipe message
		
		private TaskbarIcon tb;
		private Version Version = Assembly.GetExecutingAssembly().GetName().Version;

		public string ManifestVersion { get; set; }

		/// <summary>
		/// offers the user-created 'static' events
		/// </summary>
		public ObservableCollection<TaskObjectHandler> StaticTasks
		{
			get { return listOfStaticTasks; }
			set { listOfStaticTasks = value; }
		} private ObservableCollection<TaskObjectHandler> listOfStaticTasks;
		
		#endregion

		#region constructors

		/// <summary>
		/// default constructor
		/// </summary>
		public TaskObjectHandler()
		{
			ManifestVersion = string.Format("{0}.{1}.{2}",Version.Major,Version.Minor,Version.Build);
			
			responseQueue = new List<ResponseObjectModel>();
			listOfStaticTasks = new ObservableCollection<TaskObjectHandler>();
			
			tb = (TaskbarIcon) Application.Current.FindResource("TrayNotifyIcon");
		}

		#endregion
		
		#region methods
		
        private void P_Exited(object sender, EventArgs e)
        {
            throw new NotImplementedException();
        }
        #endregion
    }
}
