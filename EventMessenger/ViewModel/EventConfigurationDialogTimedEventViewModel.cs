/*
 * Created by SharpDevelop.
 * Date: 20.03.2017
 * Time: 11:32
 * 
 */
using EventMessenger.Model;
using EventMessenger.ViewModel;
using EventMessenger.EventObjects;

using GalaSoft.MvvmLight;
using GalaSoft.MvvmLight.Command;
using GalaSoft.MvvmLight.Messaging;

using MvvmDialogs.ViewModels;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Linq;
using EventMessenger.Model.ResponseObjects;
using System.Globalization;

namespace EventMessenger.ViewModel
{
    /// <summary>
    /// Description of TaskConfigurationDialogTimedTaskViewModel.
    /// </summary>
	public class TaskConfigurationDialogTimedTaskViewModel : ViewModelBase, IUserDialogViewModel
    {
        private Period currentPeriod;
        private EventObjectModel eventObject;
        private Scheduler scheduler;

        /// <summary>
        /// 
        /// </summary>
        /// <param name="_eventObject"></param>
        public TaskConfigurationDialogTimedTaskViewModel(object _eventObject)
        {


            if (_eventObject != null && (_eventObject as EventObjectModel).Scheduler != null && (_eventObject as EventObjectModel).Scheduler.Schedule != null && (_eventObject as EventObjectModel).Scheduler.Schedule.Count > 0)
            {
                eventObject = (_eventObject as EventObjectModel);
                currentPeriod = (_eventObject as EventObjectModel).Scheduler.Schedule[0];
                ScheduleCollection = (_eventObject as EventObjectModel).Scheduler.Schedule;
                SelectedRepeatType = (_eventObject as EventObjectModel).Scheduler.Schedule[0].RepeatType;
            }

            else
            {
                eventObject = (_eventObject as EventObjectModel);
                currentPeriod = new Period(DateTime.Now, DateTime.Now.Add(new TimeSpan(1, 0, 0)));
                ScheduleCollection = new ObservableCollection<Period>();
                SelectedRepeatType = ScheduleRepeatType.ScheduleRepeatNone;
            }

            StartTime = string.Format("{0:HH\\:mm\\:ss}", currentPeriod.Begin);

            BeginDate = currentPeriod.Begin;
            EndDate = currentPeriod.End;

            IsModal = true;

        }

        #region Dialogs

        private ObservableCollection<IDialogViewModel> dialogs = new ObservableCollection<IDialogViewModel>();
        public ObservableCollection<IDialogViewModel> Dialogs { get { return dialogs; } }

        #endregion

        #region single items

        /// <summary>
        /// 
        /// </summary>
        public bool StartTimeHasWrongFormat
        {
            get { return startTimeHasWrongFormat; }
            set
            {
                startTimeHasWrongFormat = value;
                RaisePropertyChanged("StartTimeHasWrongFormat");
            }
        }
        private bool startTimeHasWrongFormat;

        /// <summary>
        /// 
        /// </summary>
        public DateTime BeginDate
        {
            get { return beginDate; }
            set
            {
                beginDate = value;
                try
                {
                    //beginDate =			beginDate.Add(TimeSpan.Parse(startTime));
                }
                catch (Exception e)
                {

                }

                RaisePropertyChanged("BeginDate");
            }
        }
        private DateTime beginDate;

        /// <summary>
        /// 
        /// </summary>
        public DateTime EndDate
        {
            get { return endDate; }
            set
            {
                endDate = value;
                try
                {
                    //endDate = endDate.Add(TimeSpan.Parse(endTime));
                }
                catch (Exception e)
                {

                }
                RaisePropertyChanged("EndDate");
            }
        }
        private DateTime endDate;

        /// <summary>
        /// 
        /// </summary>
        public string StartTime
        {
            get { return startTime; } //TODO: Add TryCatch
            set
            {
                try
                {
                    DateTime tempDateTime;

                    if (value.Contains(":MouseWheel"))
                    {
                        tempDateTime = BeginDate.Add(new TimeSpan(0, Convert.ToInt32(value.Replace(":MouseWheel", string.Empty)) > 0 ? 15 : -15, 0));

                        BeginDate = new DateTime(tempDateTime.Ticks);
                        startTime = string.Format("{0:HH\\:mm\\:ss}", BeginDate);
                    }

                    else if (value.Length == 8 || value.Length == 5)
                    {

                        var t1 = BeginDate.ToShortDateString() + ' ' +

                            TimeSpan.ParseExact(value, "c", CultureInfo.InvariantCulture);

                        BeginDate = DateTime.Parse(t1);

                        startTime = string.Format("{0:HH\\:mm\\:ss}", value);
                    }

                    else
                    {
                        StartTimeHasWrongFormat = true;
                        startTime = value;
                        return;
                    }


                }

                catch (Exception e)
                {
                    if (e.GetType() == typeof(FormatException))
                        StartTimeHasWrongFormat = true;

                    startTime = value;
                    RaisePropertyChanged("StartTime");
                    return;
                }


                StartTimeHasWrongFormat = false;

                RaisePropertyChanged("StartTime");
            }
        }
        private string startTime;

        #endregion

        #region collections

        /// <summary>
        /// 
        /// </summary>
        public ObservableCollection<Period> ScheduleCollection
        {
            get { return scheduleCollection; }
            set
            {
                scheduleCollection = value;
                RaisePropertyChanged("ScheduleCollection");
            }
        }
        private ObservableCollection<Period> scheduleCollection;

        #endregion

        #region selected items

        /// <summary>
        /// 
        /// </summary>
        public ScheduleRepeatType SelectedRepeatType
        {
            get; set;
        }

        /// <summary>
        /// 
        /// </summary>
        public Period SelectedPeriod
        {
            get { return selectedPeriod; }
            set
            {
                selectedPeriod = value;
                RaisePropertyChanged("SelectedPeriod");
            }
        }
        private Period selectedPeriod;

        #endregion

        #region Localization

        /// <summary>
        /// Act as a proxy between RessourceLoader and View directly.
        /// </summary>
        public string LocalizationResourceSet { get; set; }

        public string Caption
        {
            get { using (var resMan = new ResourceLoader()) { return resMan.getResource("windowCaptionScheduleConfigurationDialog"); } }
        }

        #endregion

        #region commands

        /// <summary>
        /// 
        /// </summary>
        public ICommand AddDateTimeSpanCommand { get { return new RelayCommand(OnNewAddDateTimeSpanCommand); } }
        private void OnNewAddDateTimeSpanCommand()
        {
            currentPeriod = new Period();
            currentPeriod.Begin = BeginDate.Date.Add(TimeSpan.Parse(startTime)); //TODO: Add TryCatch and Log

            currentPeriod.RepeatType = SelectedRepeatType;

            if (scheduler == null)
                scheduler = new Scheduler();

            scheduler.Schedule = ScheduleCollection;

            if (currentPeriod?.Begin != null)
            {
                //				if(ScheduleCollection != null && ScheduleCollection.Count > 0)
                //				{
                //					for(int i = ScheduleCollection.Count; i > 0; i--)
                //					{
                //						if(
                //							scheduler.Exist(currentPeriod)
                //						)
                //						{
                //							if(new MessageBoxViewModel {
                //							   	Caption = "Already in list",
                //							   	Message = "This period overlaps",
                //							   	Buttons = MessageBoxButton.YesNo,
                //							   	Image = MessageBoxImage.Information
                //							   }
                //							   .Show(this.Dialogs) == MessageBoxResult.Yes)
                //							{
                //								ScheduleCollection.Add(currentPeriod);
                //								return;
                //							}
                //							else
                //								return;
                //						}
                //					}
                //					ScheduleCollection.Add(currentPeriod);
                //					return;
                //				}
                //				else if(ScheduleCollection != null)
                ScheduleCollection.Add(currentPeriod);
            }
        }

        #endregion

        #region IUserDialogViewModel Implementation

        /// <summary>
        /// gets; sets whether this dialog is modal or not
        /// </summary>
        public bool IsModal { get; private set; }
        public virtual void RequestClose()
        {
            if (this.OnCloseRequest != null)
                OnCloseRequest(this);
            else
                Close();
        }
        public event EventHandler DialogClosing;

        public ICommand OKCommand { get { return new RelayCommand(Ok); } }
        protected virtual void Ok()
        {
            if (this.OnOk != null)
                this.OnOk(this);
            else
                Close();
        }

        public ICommand CancelCommand { get { return new RelayCommand(Cancel); } }
        protected virtual void Cancel()
        {
            if (this.OnCancel != null)
                this.OnCancel(this);
            else
                Close();
        }

        public Action<TaskConfigurationDialogTimedTaskViewModel> OnOk { get; set; }
        public Action<TaskConfigurationDialogTimedTaskViewModel> OnCancel { get; set; }
        public Action<TaskConfigurationDialogTimedTaskViewModel> OnCloseRequest { get; set; }

        public void Close()
        {
            if (this.DialogClosing != null)
                this.DialogClosing(this, new EventArgs());
        }

        public void Show(IList<IDialogViewModel> collection)
        {
            collection.Add(this);
        }

        #endregion IUserDialogViewModel Implementation
    }
}
