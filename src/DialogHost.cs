using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ZoomHelper
{
    internal sealed class DialogHost
    {
        private readonly FrameworkElement body;
        private readonly Border layer;
        private readonly ContentControl presenter;
        private readonly Stack<Dialog> dialogs = new Stack<Dialog>();

        internal bool IsOpen { get { return dialogs.Count > 0; } }
        internal bool IsBusy { get; set; }
        internal bool CanOfferUpdate { get { return !IsBusy && (!IsOpen || dialogs.Peek().AllowsUpdate); } }
        internal event Action Changed;

        internal DialogHost(Window window)
        {
            body = (FrameworkElement)window.FindName("DirectoryBody");
            layer = (Border)window.FindName("DialogLayer");
            presenter = (ContentControl)window.FindName("DialogContent");
            window.PreviewKeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (!IsOpen || args.Key != Key.Escape)
                    return;
                args.Handled = true;
                if (!IsBusy)
                    (dialogs.Peek().OnEscape ?? Close)();
            };
        }

        internal void Show(FrameworkElement view, IInputElement focus, Action onEscape = null, bool allowsUpdate = false)
        {
            dialogs.Push(new Dialog(view, Keyboard.FocusedElement, onEscape, allowsUpdate));
            Present(view, focus);
        }

        internal void Close()
        {
            if (!IsOpen || IsBusy)
                return;
            Dialog current = dialogs.Pop();
            Present(IsOpen ? dialogs.Peek().View : null, current.PreviousFocus);
        }

        private void Present(FrameworkElement view, IInputElement focus)
        {
            presenter.Content = view;
            layer.Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;
            body.IsEnabled = !IsOpen;
            var changed = Changed;
            if (changed != null)
                changed();
            if (focus != null || view == null)
            {
                presenter.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (!ReferenceEquals(presenter.Content, view))
                        return;
                    var element = focus as UIElement;
                    if (element != null && element.IsVisible && element.IsEnabled)
                        Keyboard.Focus(focus);
                    else if (view == null && body.IsVisible)
                        body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                }));
            }
        }

        internal void Notify(string title, string message, Action completed = null)
        {
            ShowNotice(title, message, Localize.Get("Okay"), false, completed);
        }

        internal void Confirm(string title, string message, string action, Action confirmed)
        {
            ShowNotice(title, message, action, true, confirmed);
        }

        private void ShowNotice(string title, string message, string action, bool canCancel, Action confirmed)
        {
            var view = Program.Load<Border>("Notice.xaml");
            ((TextBlock)view.FindName("NoticeTitle")).Text = title;
            ((TextBlock)view.FindName("NoticeText")).Text = message;
            var cancel = (Button)view.FindName("CancelNotice");
            var accept = (Button)view.FindName("AcceptNotice");
            cancel.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
            accept.Content = action;
            accept.IsDefault = !canCancel;

            Action complete = delegate
            {
                Close();
                if (confirmed != null)
                    confirmed();
            };
            accept.Click += delegate { complete(); };
            cancel.Click += delegate { Close(); };
            Show(view, canCancel ? cancel : accept, canCancel ? null : complete);
        }

        private sealed class Dialog
        {
            internal readonly FrameworkElement View;
            internal readonly IInputElement PreviousFocus;
            internal readonly Action OnEscape;
            internal readonly bool AllowsUpdate;

            internal Dialog(FrameworkElement view, IInputElement previousFocus, Action onEscape, bool allowsUpdate)
            {
                View = view;
                PreviousFocus = previousFocus;
                OnEscape = onEscape;
                AllowsUpdate = allowsUpdate;
            }
        }
    }
}
