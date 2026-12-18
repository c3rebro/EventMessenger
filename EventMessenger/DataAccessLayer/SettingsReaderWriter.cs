using System;
using System.Windows;
using System.Reflection;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Xml;

namespace EventMessenger
{
	/// <summary>
	/// Description of BasicCardSettings.
	/// </summary>
	public class SettingsReaderWriter
	{
		
		#region fields
		readonly string _settingsFileFileName = "settings.xml";
		readonly Version Version = Assembly.GetExecutingAssembly().GetName().Version;

		private string language;
		private bool hasDebugConsole;
		private bool autoLoadDB;
		
		private readonly string appDataPath;
		private readonly string startupPath;
		
		/// <summary>
		/// 
		/// </summary>
		public string DefaultLanguage
		{
			get	{ ReadSettings(); return language; }
			set { language = value; SaveSettings(); }
		}
		
		/// <summary>
		/// 
		/// </summary>
		public bool HasDebugConsole
		{
			get { ReadSettings(); return hasDebugConsole;}
			set { hasDebugConsole = value; SaveSettings(); }
		}

		/// <summary>
		/// 
		/// </summary>
		public bool AutoLoadDB
		{
			get { ReadSettings(); return autoLoadDB; }
			set { autoLoadDB = value; SaveSettings(); }
		}
		
		#endregion
		
		#region constructors
		/// <summary>
		/// 
		/// </summary>
		public SettingsReaderWriter()
		{
			try{
				appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
				
				appDataPath = Path.Combine(appDataPath, "EventMessenger");
				
				if(!Directory.Exists(appDataPath))
					Directory.CreateDirectory(appDataPath);
			}
			catch(Exception e)
			{
				LogWriter.CreateLogEntry(string.Format("{0}\n{1}",e.Message, e.InnerException != null ? e.InnerException.Message : ""));
			}
			
			
		}
		#endregion
		
		#region methods
		/// <summary>
		/// 
		/// </summary>
		public void SaveSettings() // create the basic settingsfile stucture
		{
			try {
				
				XmlDocument doc = new XmlDocument();
				doc.Load(Path.Combine(appDataPath,_settingsFileFileName));
				
				if (doc.SelectSingleNode("//defaultSettings") == null) {
					XmlElement defaultSettingsElem = doc.CreateElement("defaultSettings");
					XmlAttribute languageAttr = doc.CreateAttribute("defaultLanguage");
					XmlAttribute hasDebugConsoleAttr = doc.CreateAttribute("hasDebugConsole");
					XmlAttribute autoLoadDBAttr = doc.CreateAttribute("autoLoadDB");
					
					languageAttr.Value = "english";
					hasDebugConsoleAttr.Value = "false";
					autoLoadDBAttr.Value = "false";
					
					defaultSettingsElem.Attributes.Append(languageAttr);
					defaultSettingsElem.Attributes.Append(hasDebugConsoleAttr);
					defaultSettingsElem.Attributes.Append(autoLoadDBAttr);
					
					doc.DocumentElement.AppendChild(defaultSettingsElem);
					doc.Save(Path.Combine(appDataPath,_settingsFileFileName));
				}
				
				else
				{
					try {
						XmlNode node = doc.SelectSingleNode("//defaultSettings");
						node.Attributes["hasDebugConsole"].Value = hasDebugConsole.ToString();
						node.Attributes["defaultLanguage"].Value = language;
						node.Attributes["autoLoadDB"].Value = autoLoadDB.ToString();
						
						doc.Save(Path.Combine(appDataPath,_settingsFileFileName));
						
					} catch (XmlException e) {
						LogWriter.CreateLogEntry(string.Format("{0}\n{1}",e.Message, e.InnerException != null ? e.InnerException.Message : ""));
						Environment.Exit(0);
					}
				}
				
				ReadSettings();
				
			} catch (XmlException e) {
				LogWriter.CreateLogEntry(string.Format("{0}\n{1}",e.Message, e.InnerException != null ? e.InnerException.Message : ""));
				Environment.Exit(0);
			}
		}
		
		public void ReadSettings()
		{
			try{
				if (!File.Exists(Path.Combine(appDataPath,_settingsFileFileName))) {
					XmlWriter writer = XmlWriter.Create(Path.Combine(appDataPath,_settingsFileFileName));
					writer.WriteStartDocument();
					writer.WriteStartElement("EventMessengerSettings");
					
					writer.WriteEndElement();
					writer.Close();
					
					SaveSettings();
					
				}
				
				else if (File.Exists(Path.Combine(appDataPath,_settingsFileFileName))) {
					
					XmlDocument doc = new XmlDocument();
					doc.Load(Path.Combine(appDataPath,_settingsFileFileName));
					
					try {
						XmlNode node = doc.SelectSingleNode("//defaultSettings");
						
						language = node.Attributes["defaultLanguage"].Value;
						hasDebugConsole = Convert.ToBoolean(node.Attributes["hasDebugConsole"].Value);
						autoLoadDB = Convert.ToBoolean(node.Attributes["autoLoadDB"].Value);
						
					} catch (XmlException e) {
						LogWriter.CreateLogEntry(string.Format("{0}\n{1}",e.Message, e.InnerException != null ? e.InnerException.Message : ""));
						Environment.Exit(0);
					}
				}
			}
			
			catch(Exception e)
			{
				LogWriter.CreateLogEntry(string.Format("{0}\n{1}",e.Message, e.InnerException != null ? e.InnerException.Message : ""));
			}

		}
		#endregion
	}
}
