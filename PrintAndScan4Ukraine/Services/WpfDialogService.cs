using System;
using System.Windows;
using System.Windows.Controls;

namespace PrintAndScan4Ukraine.Services
{
    /// <summary>WPF implementation of <see cref="IDialogService"/>.</summary>
    public sealed class WpfDialogService : IDialogService
    {
        public void ShowMessage(string message, string? title = null, DialogIcon icon = DialogIcon.Information)
        {
            MessageBox.Show(message, title ?? string.Empty, MessageBoxButton.OK, ToMessageBoxImage(icon));
        }

        public void ShowError(string message, string? title = null)
        {
            MessageBox.Show(message, title ?? string.Empty, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        public bool Confirm(string message, string? title = null, DialogIcon icon = DialogIcon.Question)
        {
            return MessageBox.Show(message, title ?? string.Empty, MessageBoxButton.YesNo, ToMessageBoxImage(icon)) == MessageBoxResult.Yes;
        }

        public bool AskOkCancel(string message, string? title = null, DialogIcon icon = DialogIcon.Warning)
        {
            return MessageBox.Show(message, title ?? string.Empty, MessageBoxButton.OKCancel, ToMessageBoxImage(icon)) == MessageBoxResult.OK;
        }

        public string? Prompt(string message, string? title = null, string? defaultValue = null)
        {
            var window = new Window
            {
                Title = title ?? string.Empty,
                Width = 420,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Owner = Application.Current?.MainWindow
            };

            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });

            var input = new TextBox
            {
                Text = defaultValue ?? string.Empty,
                Margin = new Thickness(0, 12, 0, 12)
            };
            panel.Children.Add(input);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };

            ok.Click += (_, _) => { window.DialogResult = true; window.Close(); };
            cancel.Click += (_, _) => { window.DialogResult = false; window.Close(); };

            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);

            window.Content = panel;
            window.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };

            return window.ShowDialog() == true ? input.Text : null;
        }

        private static MessageBoxImage ToMessageBoxImage(DialogIcon icon) => icon switch
        {
            DialogIcon.Information => MessageBoxImage.Information,
            DialogIcon.Warning => MessageBoxImage.Warning,
            DialogIcon.Error => MessageBoxImage.Error,
            DialogIcon.Question => MessageBoxImage.Question,
            _ => MessageBoxImage.None
        };
    }
}
