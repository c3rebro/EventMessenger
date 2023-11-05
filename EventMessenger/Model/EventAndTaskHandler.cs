/*
 * Created by SharpDevelop.
 * Date: 04.11.2017
 * Time: 10:13
 *
 */

using EventMessenger.EventObjects;
using EventMessenger.TaskObjects;

using System;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Xml.Serialization;

using GalaSoft.MvvmLight;

namespace RFiDGear.Model
{
    /// <summary>
    /// Description of ChipTaskHandlerModel.
    /// </summary>
    [XmlInclude(typeof(TaskObjectModel))]
    [XmlInclude(typeof(EventObjectModel))]
    public class EventAndTaskService : ViewModelBase
    {
        private readonly Version Version = Assembly.GetExecutingAssembly().GetName().Version;

        public EventAndTaskService()
        {
            Collection = new ObservableCollection<object>();
            ManifestVersion = string.Format("{0}.{1}.{2}", Version.Major, Version.Minor, Version.Build);
        }

        public Type GetType(int _index)
        {
            return (Collection != null && Collection.Count > 0) ? Collection[_index].GetType() : null;
        }
        public Type GetType(object _object)
        {
            return (Collection != null && Collection.Count > 0) ? Collection[Collection.IndexOf(_object)].GetType() : null;
        }

        /// <summary>
        ///
        /// </summary>
        public string ManifestVersion
        {
            get; set;
        }

        /// <summary>
        /// Exposing all Tasks as 
        /// </summary>
        public ObservableCollection<object> Collection
        {
            get => taskCollection;
            set
            {
                taskCollection = value;
                RaisePropertyChanged("Collection");
            }
        }

        private ObservableCollection<object> taskCollection;
    }
}