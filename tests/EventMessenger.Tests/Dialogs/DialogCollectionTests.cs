using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using EventMessenger.ViewModel;
using MvvmDialogs.ViewModels;
using Xunit;

namespace EventMessenger.Tests.Dialogs
{
    public class DialogCollectionTests
    {
        private sealed class FakeDialog : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IDialogViewModel
        {
            public void RequestClose()
            {
            }
        }

        /// <summary>
        /// What DialogBehavior does for a modal dialog or a message box: the dialog is shown from inside the Add notification, and
        /// removed again from inside that same notification when the user has closed it.
        /// </summary>
        private static void ShowAndCloseInsideTheNotification(ObservableCollection<IDialogViewModel> dialogs)
        {
            dialogs.CollectionChanged += (sender, args) =>
            {
                if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)
                    foreach (IDialogViewModel dialog in args.NewItems)
                        dialogs.Remove(dialog);
            };
        }

        [Fact]
        public void A_dialog_closed_inside_the_add_notification_can_be_removed_and_the_removal_is_announced()
        {
            var dialogs = new DialogCollection();
            var removed = 0;
            dialogs.DialogRemoved += () => removed++;
            ShowAndCloseInsideTheNotification(dialogs);

            dialogs.Add(new FakeDialog());

            Assert.Empty(dialogs);
            Assert.Equal(1, removed);
        }

        [Fact]
        public void The_removal_is_announced_after_the_listeners_of_the_collection_have_been_told()
        {
            var dialogs = new DialogCollection();
            var order = new System.Collections.Generic.List<string>();
            dialogs.CollectionChanged += (s, e) => order.Add(e.Action.ToString());
            dialogs.DialogRemoved += () => order.Add("saved");
            var dialog = new FakeDialog();

            dialogs.Add(dialog);
            dialogs.Remove(dialog);

            Assert.Equal(new[] { "Add", "Remove", "saved" }, order);
        }

        [Fact]
        public void Why_a_second_collection_listener_must_not_exist()
        {
            // the trap itself: with a second CollectionChanged listener the removal inside the notification throws
            var dialogs = new ObservableCollection<IDialogViewModel>();
            ShowAndCloseInsideTheNotification(dialogs);
            dialogs.CollectionChanged += (s, e) => { };

            Assert.Throws<InvalidOperationException>(() => dialogs.Add(new FakeDialog()));
        }

        [Fact]
        public void The_main_window_does_not_listen_to_the_collection_itself()
        {
            var source = File.ReadAllText(FindSource("ViewModel", "MainWindowViewModel.cs"));

            Assert.DoesNotContain("ialogs.CollectionChanged +=", source);
            Assert.Contains("new DialogCollection()", source);
        }

        private static string FindSource(string folder, string file)
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "src", "EventMessenger.App", folder, file);

                if (File.Exists(candidate))
                    return candidate;
            }

            throw new FileNotFoundException(file);
        }
    }
}
