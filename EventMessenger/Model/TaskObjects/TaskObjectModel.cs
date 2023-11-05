/*
 * Created by SharpDevelop.
 * Date: 23.02.2017
 * Time: 00:21
 * 
 */
using GalaSoft.MvvmLight;

using EventMessenger.Model;
using EventMessenger.Model.ResponseObjects;

using System;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using System.Collections.ObjectModel;


namespace EventMessenger.TaskObjects
{
    /// <summary>
    /// Description of TaskObjectModel.
    /// </summary>
    [XmlRootAttribute("TaskObjectModel", IsNullable = false)]
	public class TaskObjectModel : ViewModelBase
	{
		/// <summary>
		/// Default Constructor
		/// </summary>
		public TaskObjectModel()
		{
			responseCollection = new ObservableCollection<ResponseObjectModel>();
			IsDynamicTask = false;

			//selectedResponse = responseCollection[0];

			TaskObjectID = new Random().Next();
		}

        /// <summary>
        /// Constructor for Unlocking Event Model
        /// </summary>
        /// <param name="taskName"></param>
        /// <param name="taskType"></param>
        /// <param name="lockingPlanName"></param>
        /// <param name="transponderName"></param>
        /// <param name="lockName"></param>
        /// <param name="sID"></param>
        /// <param name="transponderPHI"></param>
        /// <param name="lockPHI"></param>
        public TaskObjectModel(string taskName, string taskType, string lockingPlanName, string transponderName, string lockName, int sID, string transponderPHI, string lockPHI, string accessType)
		{
			Regex removeNonAlphaNumeric = new Regex("[^a-zA-Z0-9äöü -]");

			responseCollection = new ObservableCollection<ResponseObjectModel>();
			//responseList = new ObservableCollection<string>(new String[] {"N/A"});
			TransponderModel = new TransponderModel(removeNonAlphaNumeric.Replace(transponderName, string.Empty).Trim(),
													removeNonAlphaNumeric.Replace(transponderPHI, string.Empty).Trim(),
													new LockModel(
														removeNonAlphaNumeric.Replace(lockPHI, string.Empty).Trim(),
														removeNonAlphaNumeric.Replace(lockName, string.Empty).Trim()
													));

			TransponderModel.SelectedTransponderTriggerType = accessType;
			//selectedResponse = responseList[0];

			Name = taskName; Type = taskType;

            _taskType = taskType;
            _taskName = taskName;

			switch (taskType)
			{
				case "UnlockingEvent":
					HasConfiguration = false;
					IsDynamicTask = true;
					break;
			}
		}

        /// <summary>
        /// Constructor for DoorMonitoring Task Model
        /// </summary>
        /// <param name="taskName"></param>
        /// <param name="taskType"></param>
        /// <param name="lockingPlanName"></param>
        /// <param name="lockName"></param>
        /// <param name="sID"></param>
        /// <param name="lockPHI"></param>
        public TaskObjectModel(string taskName, string taskType, string lockingPlanName, string lockName, int sID, string lockPHI)
		{
			Regex removeNonAlphaNumeric = new Regex("[^a-zA-Z0-9äöü -]");

			responseCollection = new ObservableCollection<ResponseObjectModel>();
			//responseList = new ObservableCollection<string>(new String[] {"N/A"});
			TransponderModel = new TransponderModel("$dont care",
													"$dont care",
													new LockModel(
														removeNonAlphaNumeric.Replace(lockPHI, string.Empty).Trim(),
														removeNonAlphaNumeric.Replace(lockName, string.Empty).Trim(),
                                                        taskType
                                                    ));

			//selectedResponse = responseList[0];

			Name = taskName; Type = taskType;

            _taskType = taskType;
            _taskName = taskName;

			switch (taskType)
			{
				case "UnlockingEvent":
                    break;

                default:
					HasConfiguration = false;
                    IsDynamicTask = true;
					break;
			}
		}

        /// <summary>
        /// Constructor to create Task Model
        /// </summary>
        /// <param name="taskName"></param>
        /// <param name="taskType"></param>
        /// <param name="addr"></param>
        /// <param name="inputNumber"></param>
        /// <param name="edgeType"></param>
        public TaskObjectModel(string taskName, string taskType, string addr, string inputNumber, string edgeType)
		{
			InputModel = new InputModel(inputNumber, edgeType, addr);
			Name = taskName;
			Type = taskType;
		}

		#region public properties

		/// <summary>
		/// Auto Property 'TransponderModel'
		/// usage:
		/// 1. injecting nessassary 'dont care' flags into live events to make 'equals' work
		/// </summary>
		public TransponderModel TransponderModel { get; set; }

		/// <summary>
		/// Auto Property 'InputModel'
		/// usage:
		/// 1. injecting nessassary 'dont care' flags into live events to make 'equals' work
		/// </summary>
		public InputModel InputModel { get; set; }

		/// <summary>
		/// 
		/// </summary>
		public RunAppModel AppModel { get; set; }

        /// <summary>
        /// 
        /// </summary>
        public Scheduler Scheduler
        {
            get; set;
        }
        #endregion

        #region Event Related Properties

        /// <summary>
        /// 
        /// </summary>
        public int TaskObjectID
		{
			get; set;
		}
		
		private bool _hasConfiguration;
		public bool HasConfiguration
		{
			get { return _hasConfiguration; }
			set { _hasConfiguration = value; }
		}
		
		/// <summary>
		/// 
		/// </summary>
		public bool IsDynamicTask
        { get; set; }
		
		/// <summary>
		/// 
		/// </summary>
		public bool IsSelected
		{
			get { return isSelected; }
			set {
				isSelected = value;
				RaisePropertyChanged("IsSelected");
			}
		} private bool isSelected;
		
		private bool _isEnabled;
		public bool IsEnabled
		{
			get { return _isEnabled; }
			set { _isEnabled = value;
				RaisePropertyChanged("IsEnabled");
			}
		}
		
		private string _taskName;
		public string Name
        {
			get { return _taskName;}
			set { _taskName = value;
				RaisePropertyChanged("Name");
			}
		}

		private string _taskDescription;
		public string Description
		{
			get { return _taskDescription;}
			set { _taskDescription = value;
				RaisePropertyChanged("Description");
			}
		}
		
		private string _taskType;
		public string Type
        {
			get { return _taskType; }
			set { _taskType = value;
				RaisePropertyChanged("Type");
			}
		}
		
		/// <summary>
		/// 
		/// </summary>
		public ObservableCollection<ResponseObjectModel> ResponseCollection
		{
			get { return responseCollection; }
			set { responseCollection = value;
				RaisePropertyChanged("SelectedResponse");
				RaisePropertyChanged("ResponseCollection");
			}
		} private ObservableCollection<ResponseObjectModel> responseCollection;

		#endregion
		
		#region eventmodelbased datasource for datagrid cells
		
		/// <summary>
		/// 
		/// </summary>
		public string LastSeenDataGridRowContent {
			get { return lastSeen; }
			set { lastSeen = value; RaisePropertyChanged("LastSeenDataGridRowContent"); }
		} private string lastSeen;

		#endregion
		
		#region eyualitycomparer member implementations
		
		/// <summary>
		/// Provides a Method to Compare Instantiated EventObjectModels with Different ones from a static List
		/// </summary>
		/// <param name="obj">The object to check for equality</param>
		/// <returns>true if 'this' and obj are the same. false otherwise</returns>
		public override bool Equals(Object obj)
		{
			if (obj == null || !(obj is TaskObjectModel))
				return false;

            TaskObjectModel tempTaskObject = (obj as TaskObjectModel);

            if (TaskObjectID == (obj as TaskObjectModel).TaskObjectID)
            {
                return true;
            }

			return false;
		}

		/// <summary>
		/// Generates a hash code to identify each event. nessassary to check for equality
		/// </summary>
		/// <returns>Integer Hash of relevant properties</returns>
		public override int GetHashCode()
		{
			return TaskObjectID.GetHashCode();
		}
		
		#endregion
	}
	

}
