/*
 * Created by SharpDevelop.
 * Date: 02/26/2017
 * Time: 23:13
 * 
 */
using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace EventMessenger.View
{
	/// <summary>
	/// Interaction logic for EventConfigurationDialogUnlockingEvent.xaml
	/// </summary>
	public partial class TaskConfigurationDialogTimedTask : Window
	{
		public TaskConfigurationDialogTimedTask()
		{
			InitializeComponent();
		}

        void TextBoxStartTimeMouseWheelUsed(object sender, MouseWheelEventArgs e)
        {
            if (e.Delta <= 0)
                startTimeTextBox.Text = e.Delta.ToString() + ":MouseWheel";
            else
                startTimeTextBox.Text = e.Delta.ToString() + ":MouseWheel";
        }
    }
}