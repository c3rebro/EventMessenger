/*
 * Created by SharpDevelop.
 * Date: 27.09.2017
 * Time: 21:28
 *
 */
using System.Collections.ObjectModel;
using System.Xml.Serialization;

namespace EventMessenger.Model.ResponseObjects
{
	/// <summary>
	/// The editing model of a KMTronic response: the device and its contacts. What happens on an event is done by <c>KMTronicRelays</c>
	/// (Core) from the <c>KMTronicResponseConfig</c> that <c>ConfigMapper.ToKMTronicConfig</c> makes of this model.
	/// </summary>
	[XmlRootAttribute("KMTronicModel", IsNullable = false)]
	public class KMTronicModel
	{
		public KMTronicDeviceType DeviceType;
		public ObservableCollection<RelayContact> RelayContactCollection;

		public string UserName { get; set; }
		public string Password { get; set; }

		public string HostName { get; set; }
		public int PortNumber { get; set; }

		public ResponseObjectModel ResponseObjectModel;

		public KMTronicModel()
		{
		}

		public KMTronicModel(KMTronicDeviceType _device, string _hostName = "localhost", int _portNumber = 80, string _userName = "admin", string _password = "admin")
		{
			UserName = _userName;
			Password = _password;

			HostName = _hostName;
			PortNumber = _portNumber;

			DeviceType = _device;

			RelayContactCollection = new ObservableCollection<RelayContact>();
		}
	}
}
