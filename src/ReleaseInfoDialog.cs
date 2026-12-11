using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ZoomHelper
{
    internal static class ReleaseInfoDialog
    {
        private static readonly Regex Comments = new Regex(@"<!--[\s\S]*?-->");
        private static readonly Regex Heading = new Regex(@"^#{1,6}\s+(.+)$");
        private static readonly Regex Bullet = new Regex(@"^(?:[-*+]|\d+[.)])\s+(.+)$");
        private static readonly Regex InlineMarkup = new Regex(@"\x60([^\x60]+)\x60|\*\*([^*]+)\*\*|\[([^\]]+)\]\([^)]+\)");

        internal static void Show(DialogHost dialogs, string title, string summary, Version version, string notes,
            Func<Action<string>, Task> installUpdate = null)
        {
            var view = Program.Load<Border>("ReleaseInfo.xaml");
            ((TextBlock)view.FindName("ReleaseTitle")).Text = title;
            ((TextBlock)view.FindName("ReleaseSummary")).Text = summary;
            ((TextBlock)view.FindName("NotesHeading")).Text = Localize.Format("ReleaseNotesHeading", version);

            var document = FormatNotes(notes);
            if (installUpdate == null)
            {
                using (var resource = typeof(ReleaseInfoDialog).Assembly.GetManifestResourceStream("LICENSE"))
                using (var reader = new StreamReader(resource))
                    document.Blocks.Add(new Paragraph(new Run(reader.ReadToEnd())) { Margin = new Thickness(0, 12, 0, 0) });
            }
            ((FlowDocumentScrollViewer)view.FindName("NotesBody")).Document = document;
            ((Border)view.FindName("NotesPanel")).Visibility = document.Blocks.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

            var accept = (Button)view.FindName("AcceptRelease");
            var cancel = (Button)view.FindName("CancelRelease");
            if (installUpdate == null)
            {
                cancel.Visibility = Visibility.Collapsed;
                accept.Content = Localize.Get("Okay");
                accept.IsDefault = true;
                accept.Click += delegate { dialogs.Close(); };
                dialogs.Show(view, accept);
                return;
            }

            var progress = (FrameworkElement)view.FindName("UpdateProgress");
            var status = (TextBlock)view.FindName("UpdateProgressText");
            accept.Content = Localize.Get("UpdateInstallRestart");
            cancel.Click += delegate { dialogs.Close(); };
            accept.Click += async delegate
            {
                if (!accept.IsEnabled)
                    return;

                accept.IsEnabled = false;
                cancel.IsEnabled = false;
                progress.Visibility = Visibility.Visible;
                await installUpdate(message => status.Text = message);
            };
            dialogs.Show(view, cancel);
        }

        internal static FlowDocument FormatNotes(string notes)
        {
            var document = new FlowDocument
            {
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                Foreground = (Brush)Application.Current.FindResource("Text"),
                PagePadding = new Thickness(0, 0, 8, 0),
                TextAlignment = TextAlignment.Left,
                LineHeight = 20
            };

            List list = null;
            foreach (string raw in Comments.Replace(notes ?? "", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0)
                {
                    list = null;
                    continue;
                }

                var item = Bullet.Match(line);
                if (item.Success)
                {
                    if (list == null)
                    {
                        list = new List { Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(17, 0, 0, 0) };
                        document.Blocks.Add(list);
                    }
                    list.ListItems.Add(new ListItem(ParagraphFor(item.Groups[1].Value)));
                    continue;
                }

                list = null;
                var heading = Heading.Match(line);
                var paragraph = ParagraphFor(heading.Success ? heading.Groups[1].Value : line);
                if (heading.Success)
                {
                    paragraph.FontWeight = FontWeights.SemiBold;
                    paragraph.Foreground = (Brush)Application.Current.FindResource("Accent");
                    paragraph.Margin = new Thickness(0, 4, 0, 5);
                }
                document.Blocks.Add(paragraph);
            }
            return document;
        }

        private static Paragraph ParagraphFor(string text)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 5) };
            int position = 0;
            foreach (Match token in InlineMarkup.Matches(text))
            {
                if (token.Index > position)
                    paragraph.Inlines.Add(new Run(text.Substring(position, token.Index - position)));
                if (token.Groups[1].Success)
                    paragraph.Inlines.Add(new Run(token.Groups[1].Value) { FontFamily = new FontFamily("Consolas") });
                else if (token.Groups[2].Success)
                    paragraph.Inlines.Add(new Bold(new Run(token.Groups[2].Value)));
                else
                    paragraph.Inlines.Add(new Run(token.Groups[3].Value));
                position = token.Index + token.Length;
            }
            if (position < text.Length)
                paragraph.Inlines.Add(new Run(text.Substring(position)));
            return paragraph;
        }
    }
}
