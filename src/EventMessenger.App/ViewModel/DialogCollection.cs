using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;

using MvvmDialogs.ViewModels;

namespace EventMessenger.ViewModel
{
	/// <summary>
	/// The dialogs of the main window. <c>DialogBehavior</c> shows a dialog from inside the Add notification and, for a modal dialog
	/// or a message box, removes it again from inside that same notification when it is closed. An ObservableCollection allows that
	/// only while it has exactly one CollectionChanged listener - a second one (to save the configuration after a dialog) makes
	/// every modal dialog throw "Cannot change ObservableCollection during a CollectionChanged event" at the moment it closes.
	/// Anything else that wants to know about closed dialogs therefore subscribes to <see cref="DialogRemoved"/>, never to
	/// CollectionChanged.
	/// </summary>
	public sealed class DialogCollection : ObservableCollection<IDialogViewModel>
	{
		/// <summary>A dialog was closed and removed. Raised after the listeners of CollectionChanged have been told.</summary>
		public event Action DialogRemoved;

		protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
		{
			base.OnCollectionChanged(e);

			if (e.Action == NotifyCollectionChangedAction.Remove)
				DialogRemoved?.Invoke();
		}
	}
}
