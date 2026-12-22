using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BlueForge.Models;
using BlueForge.Services;

namespace BlueForge.Views
{
    public static class DialogWindows
    {
        public static bool ShowConfirm(
            Window owner,
            string title,
            string body,
            string confirmText,
            bool destructive,
            IEnumerable<string> listItems = null)
        {
            var win = CreateBaseDialog(owner, title, 440);
            var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 20) };

            var heading = new TextBlock
            {
                Text = title,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            stack.Children.Add(heading);

            var desc = new TextBlock
            {
                Text = body,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 12)
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            stack.Children.Add(desc);

            if (listItems != null)
            {
                var listBorder = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 14),
                    MaxHeight = 160
                };
                listBorder.SetResourceReference(Border.BackgroundProperty, "RaisedBrush");
                listBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

                var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                var listStack = new StackPanel();
                foreach (var item in listItems)
                {
                    var tb = new TextBlock
                    {
                        Text = item,
                        FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                        FontSize = 11.5,
                        Margin = new Thickness(0, 2, 0, 2)
                    };
                    tb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                    listStack.Children.Add(tb);
                }
                sv.Content = listStack;
                listBorder.Child = sv;
                stack.Children.Add(listBorder);
            }

            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0)
            };

            var cancelBtn = new Button
            {
                Content = LocalizationService.Get("BtnCancel"),
                IsCancel = true,
                MinWidth = 76,
                Margin = new Thickness(0, 0, 8, 0)
            };
            cancelBtn.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButtonStyle");
            cancelBtn.Click += (s, e) => { win.DialogResult = false; win.Close(); };

            var okBtn = new Button
            {
                Content = confirmText,
                MinWidth = 88
            };
            okBtn.SetResourceReference(FrameworkElement.StyleProperty, destructive ? "DangerButtonStyle" : "PrimaryButtonStyle");
            okBtn.Click += (s, e) => { win.DialogResult = true; win.Close(); };

            btnRow.Children.Add(cancelBtn);
            btnRow.Children.Add(okBtn);
            stack.Children.Add(btnRow);

            win.Content = stack;
            if (destructive)
                win.Loaded += (s, e) => cancelBtn.Focus();
            return win.ShowDialog() == true;
        }

        public static string ShowExportImportChoice(Window owner)
        {
            string chosen = null;
            var win = CreateBaseDialog(owner, LocalizationService.Get("ExportImportTitle"), 460);
            var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 20) };

            var heading = new TextBlock
            {
                Text = LocalizationService.Get("ExportImportTitle"),
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

            var desc = new TextBlock
            {
                Text = LocalizationService.Get("ExportImportDesc"),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 18)
            };
            desc.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

            var actions = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var exportBtn = new Button { Content = LocalizationService.Get("BtnExportJson"), Height = 36 };
            exportBtn.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButtonStyle");
            exportBtn.Click += (s, e) => { chosen = "export"; win.Close(); };
            Grid.SetColumn(exportBtn, 0);

            var importBtn = new Button { Content = LocalizationService.Get("BtnImportJson"), Height = 36 };
            importBtn.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButtonStyle");
            importBtn.Click += (s, e) => { chosen = "import"; win.Close(); };
            Grid.SetColumn(importBtn, 2);

            actions.Children.Add(exportBtn);
            actions.Children.Add(importBtn);

            var closeBtn = new Button
            {
                Content = LocalizationService.Get("BtnClose"),
                HorizontalAlignment = HorizontalAlignment.Right,
                MinWidth = 76
            };
            closeBtn.SetResourceReference(FrameworkElement.StyleProperty, "GhostButtonStyle");
            closeBtn.Click += (s, e) => win.Close();

            stack.Children.Add(heading);
            stack.Children.Add(desc);
            stack.Children.Add(actions);
            stack.Children.Add(closeBtn);
            win.Content = stack;
            win.ShowDialog();
            return chosen;
        }

        public static bool ShowChangelog(Window owner, UpdateManifest manifest)
        {
            var title = LocalizationService.Format("ChangelogTitle", manifest.Version);
            var win = CreateBaseDialog(owner, title, 480);
            var stack = new StackPanel { Margin = new Thickness(22, 20, 22, 20) };

            var heading = new TextBlock
            {
                Text = title,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6)
            };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            stack.Children.Add(heading);

            if (!string.IsNullOrWhiteSpace(manifest.PublishedAt))
            {
                var dateTb = new TextBlock
                {
                    Text = LocalizationService.Format("ChangelogPublished", manifest.PublishedAt),
                    FontSize = 12,
                    Margin = new Thickness(0, 0, 0, 12)
                };
                dateTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                stack.Children.Add(dateTb);
            }

            var notesBorder = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 12),
                MaxHeight = 200
            };
            notesBorder.SetResourceReference(Border.BackgroundProperty, "RaisedBrush");
            notesBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var notesTb = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(manifest.Changelog) ? "—" : manifest.Changelog,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19
            };
            notesTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            sv.Content = notesTb;
            notesBorder.Child = sv;
            stack.Children.Add(notesBorder);

            if (!string.IsNullOrWhiteSpace(manifest.Sha256))
            {
                var hashTb = new TextBlock
                {
                    Text = LocalizationService.Format("ChangelogHash", manifest.Sha256),
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 16)
                };
                hashTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                stack.Children.Add(hashTb);
            }

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var closeBtn = new Button
            {
                Content = LocalizationService.Get("BtnClose"),
                MinWidth = 76,
                Margin = new Thickness(0, 0, 8, 0)
            };
            closeBtn.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButtonStyle");
            closeBtn.Click += (s, e) => { win.DialogResult = false; win.Close(); };

            var updateBtn = new Button
            {
                Content = LocalizationService.Get("BtnUpdateNow"),
                MinWidth = 96
            };
            updateBtn.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButtonStyle");
            updateBtn.Click += (s, e) => { win.DialogResult = true; win.Close(); };

            btnRow.Children.Add(closeBtn);
            btnRow.Children.Add(updateBtn);
            stack.Children.Add(btnRow);

            win.Content = stack;
            return win.ShowDialog() == true;
        }

        private static Window CreateBaseDialog(Window owner, string title, double width)
        {
            var win = new Window
            {
                Title = title,
                Width = width,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Owner = owner,
                ShowInTaskbar = false,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };
            win.SetResourceReference(Window.BackgroundProperty, "SurfaceBrush");
            win.SourceInitialized += (s, e) => ThemeService.ApplyWindowTitleBarTheme(win, ThemeService.CurrentIsDark);
            return win;
        }
    }
}
