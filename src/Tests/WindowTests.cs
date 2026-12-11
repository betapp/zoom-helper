using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;

namespace ZoomHelper.Tests
{
    internal static class WindowTests
    {
        internal static void Run()
        {
            TestRunner.Run("Workspace actions share a size and the active tab joins its panel", WorkspaceLayout);
            TestRunner.Run("Contact list puts recognized contacts first and preserves selection", RecognizedContacts);
            TestRunner.Run("First launch shows profile creation and writes nothing before save", FirstLaunch);
            TestRunner.Run("Profile picker opens in English and applies each profile's options", ProfileSwitch);
            TestRunner.Run("Each embedded catalog supplies labels and format placeholders", Languages);
            TestRunner.Run("Help opens from the menu and F1, and About shows the developer handle", HelpMenu);
            TestRunner.Run("Contact editor requires four digits for a new contact", FourDigitEditor);
            TestRunner.Run("A mocked Zoom dialog reveals a complete number in the selected conflict", ReadConflictNumber);
        }

        private static void WorkspaceLayout()
        {
            var main = new DirectoryWindow(new ContactStore(Path.GetTempPath()));
            Window window = main.Window;
            try
            {
                var body = (Grid)window.FindName("DirectoryBody");
                body.Visibility = Visibility.Visible;
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                window.Opacity = 0;
                window.ShowActivated = false;
                window.ShowInTaskbar = false;
                window.Show();
                var tabs = (TabControl)window.FindName("WorkspaceTabs");
                var contacts = (TabItem)window.FindName("ContactsTab");
                var log = (TabItem)window.FindName("ZoomLogTab");
                tabs.SelectedItem = contacts;
                foreach (string language in new[] { "en", "de", "ru", "uk", "es" })
                {
                    Localize.SetLanguage(language, Application.Current.Resources);
                    window.UpdateLayout();
                    var edit = (Button)window.FindName("Edit");
                    Assert.True(edit.ActualWidth >= 96, "The contact actions have room for text.");
                    Assert.True(((Button)window.FindName("Add")).ActualWidth > edit.ActualWidth,
                        "The compact layout keeps the new contact action readable in " + language);
                    var profileButton = (Button)window.FindName("ProfileButton");
                    Assert.True(profileButton.ActualWidth > edit.ActualWidth, "The profile name has extra room in " + language);
                    Assert.Equal(edit.ActualHeight, profileButton.ActualHeight, "The profile button matches the action height.");
                    foreach (string action in new[] { "CheckZoom", "ToggleZoom", "Remove" })
                    {
                        var button = (ButtonBase)window.FindName(action);
                        Assert.Equal(edit.ActualWidth, button.ActualWidth, action + " matches the edit width in " + language);
                        Assert.Equal(edit.ActualHeight, button.ActualHeight, action + " matches the edit height in " + language);
                    }
                }

                var contactsFrame = (Border)contacts.Template.FindName("TabFrame", contacts);
                Assert.Equal(0d, contactsFrame.BorderThickness.Bottom, "The selected Contacts tab joins its panel.");
                tabs.SelectedItem = log;
                window.UpdateLayout();
                var logFrame = (Border)log.Template.FindName("TabFrame", log);
                Assert.Equal(0d, logFrame.BorderThickness.Bottom, "The selected Log tab joins its panel.");
                Assert.Equal(1d, contactsFrame.BorderThickness.Bottom, "The inactive tab has a closed border.");
                var alert = (TextBlock)window.FindName("ZoomLogAlert");
                alert.Visibility = Visibility.Visible;
                window.UpdateLayout();
                Assert.True(alert.IsVisible, "The log indicator remains visible in the tab.");
            }
            finally
            {
                window.Close();
                Localize.SetLanguage("en", Application.Current.Resources);
            }
        }

        private static void RecognizedContacts()
        {
            Window window = Program.Load<Window>("Directory.xaml");
            try
            {
                var adler = new Contact("031", "Zoe Adler");
                var bauer = new Contact("222", "Emil Bauer");
                var clasen = new Contact("222", "Daria Clasen");
                var lehmann = new Contact("005", "Mia Lehmann");
                var zimmer = new Contact("009", "Ada Zimmer");
                var contacts = new List<Contact> { zimmer, clasen, adler, lehmann, bauer };
                var list = new ContactListView(window);
                var state = new ZoomContactPresence();
                var results = (ListBox)window.FindName("Results");
                var search = (TextBox)window.FindName("Search");
                search.TextChanged += delegate { list.Refresh(contacts, state.GetPresence, true); };
                list.Refresh(contacts, state.GetPresence, true);
                AssertOrder(results, adler, bauer, clasen, lehmann, zimmer);
                results.SelectedItem = results.Items[2];

                var scan = ZoomTests.Scan(true, "49***009", "49***222", "49***005");
                state.ApplyManualScan(contacts, ZoomContactMatch.Build(scan, contacts));
                list.UpdatePresence(state.GetPresence);
                AssertOrder(results, lehmann, zimmer, adler, bauer, clasen);
                Assert.Equal(clasen, list.Selected, "A reordered list keeps the selected contact.");
                Assert.Equal(ContactPresence.Online, state.GetPresence(bauer), "Ambiguous suffix is online only.");

                object source = results.ItemsSource;
                ContactRow topRow = results.Items.Cast<ContactRow>().First();
                state.Confirm(zimmer, scan.Participants[0], null);
                list.UpdatePresence(state.GetPresence);
                Assert.True(ReferenceEquals(source, results.ItemsSource), "A rename within the recognized group does not replace the list.");

                state.ClearObservations();
                list.UpdatePresence(state.GetPresence);
                AssertOrder(results, zimmer, adler, bauer, clasen, lehmann);
                Assert.True(results.Items.Contains(topRow), "Status changes reuse the existing filtered contact rows.");

                search.Text = "ad";
                AssertOrder(results, zimmer, adler);
                search.Text = "00";
                AssertOrder(results, zimmer, lehmann);
            }
            finally { window.Close(); }
        }

        private static void FirstLaunch()
        {
            using (var folder = new TestFolder())
            {
                var main = new DirectoryWindow(new ContactStore(folder.Path));
                try
                {
                    main.Start(folder.Path);
                    Assert.Equal("New profile", ((TextBlock)Dialog(main.Window).FindName("Heading")).Text,
                        "Empty first run opens profile creation.");
                    Assert.Equal(0, Directory.GetFiles(folder.Path).Length, "Opening the app does not create an example profile.");
                }
                finally { main.Window.Close(); }
            }
        }

        private static void ProfileSwitch()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                store.Create("Alpha", new ProfileSettings { Language = "de" });
                store.Create("Zulu", new ProfileSettings { Language = "uk", Autopilot = true, ScreenPulse = false });
                Localize.SetLanguage("es", Application.Current.Resources);
                var main = new DirectoryWindow(store);
                try
                {
                    main.Start(folder.Path);
                    var picker = Dialog(main.Window);
                    var profiles = (ListBox)picker.FindName("Profiles");
                    Assert.Equal("Profiles", AutomationProperties.GetName(profiles), "Startup profile list always uses English.");
                    Click((Button)picker.FindName("OpenProfile"));
                    Assert.Equal("de", Localize.Language, "Opening a profile applies its language.");
                    Assert.True(((Button)main.Window.FindName("CheckZoom")).IsEnabled, "Manual checking is enabled when Autopilot is off.");

                    var button = (Button)main.Window.FindName("ProfileButton");
                    Click(button);
                    var zulu = button.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Zulu"));
                    zulu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    button.ContextMenu.IsOpen = false;
                    Assert.Equal("uk", Localize.Language, "Switching changes the interface language.");
                    Assert.True(!((Button)main.Window.FindName("CheckZoom")).IsEnabled, "Autopilot disables the manual button.");
                    Assert.True(((ToggleButton)main.Window.FindName("ToggleZoom")).IsChecked == true,
                        "Autopilot is restored from the selected profile.");

                    var appMenu = ((Button)main.Window.FindName("AppMenuButton")).ContextMenu;
                    appMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
                    var pulse = appMenu.Items.OfType<MenuItem>().Single(item =>
                        Equals(item.Header, Localize.Get("ScreenPulseOption")));
                    Assert.True(!pulse.IsChecked, "The app menu reads the active profile's pulse setting.");
                    pulse.IsChecked = true;
                    pulse.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.Equal((bool?)true, store.Load("Zulu").ScreenPulse, "The menu saves the pulse choice in that profile.");
                    Assert.Equal((bool?)null, store.Load("Alpha").ScreenPulse, "The other profile is unaffected.");
                }
                finally
                {
                    main.Window.Close();
                    Localize.SetLanguage("en", Application.Current.Resources);
                }
            }
        }

        private static void Languages()
        {
            var resources = Application.Current.Resources;
            var expectedLabels = new Dictionary<string, string>
            {
                { "en", "Check Zoom" },
                { "de", "Zoom prüfen" },
                { "ru", "Проверить Zoom" },
                { "uk", "Перевірити Zoom" },
                { "es", "Comprobar Zoom" }
            };
            try
            {
                foreach (var language in expectedLabels)
                {
                    Localize.SetLanguage(language.Key, resources);
                    Assert.Equal("Zoom Phone Helper " + (char)183 + " " + Program.AppVersion, Localize.Format("AppTitle", Program.AppVersion), "The title labels the installed version.");
                    Assert.True(Localize.Get("About").Contains("Zoom Phone Helper"), "The About label uses the new name.");
                    Assert.Equal(language.Value, Localize.Get("CheckZoom"), "Load the translated label for " + language.Key);
                    Assert.Equal(language.Value, (string)resources["Loc.CheckZoom"], "WPF resources use the selected catalog.");
                    Assert.True(!string.IsNullOrWhiteSpace(Localize.Get("Help")) &&
                        Localize.Get("HelpAutopilotText").Contains("10") &&
                        !string.IsNullOrWhiteSpace(Localize.Get("HelpConflictsText")),
                        "The help sections and ten-second check interval are available in the selected language.");
                    Assert.True(Localize.Get("AboutDetails").Contains("@mullewapp"), "The developer handle is present.");
                    string count = Localize.Format("FilteredContactCount", 41, 52);
                    Assert.True(count.Contains("41") && count.Contains("52"), "Both count arguments are preserved.");
                }
            }
            finally { Localize.SetLanguage("en", resources); }
        }

        private static void HelpMenu()
        {
            using (var folder = new TestFolder())
            {
                var store = new ContactStore(folder.Path);
                store.Create("Help test", new ProfileSettings { Language = "en" });
                var main = new DirectoryWindow(store);
                Window window = main.Window;
                try
                {
                    main.Start(folder.Path);
                    Click((Button)Dialog(window).FindName("OpenProfile"));
                    var menu = ((Button)window.FindName("AppMenuButton")).ContextMenu;
                    var expectedHeaders = new[] { "Pulse the participant list", "Check for updates", "Help", "About Zoom Phone Helper", "GitHub" };
                    Assert.True(menu.Items.OfType<MenuItem>().Select(item => item.Header).SequenceEqual(expectedHeaders),
                        "The menu lists the app actions in order, followed by GitHub.");
                    var repository = (MenuItem)menu.Items[menu.Items.Count - 1];
                    var gitIcon = repository.Icon as System.Windows.Shapes.Path;
                    Assert.True(gitIcon != null && gitIcon.Data != null, "The repository link has a Git branch icon.");
                    Assert.Equal(Program.UpdatePageUrl, repository.ToolTip, "The repository link displays the configured GitHub address.");
                    var help = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Help"));
                    Assert.Equal("F1", help.InputGestureText, "The help menu item shows the keyboard shortcut.");
                    help.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    var view = Dialog(window);
                    Assert.Equal("Help", ((TextBlock)view.FindName("HelpTitle")).Text, "The menu opens the help dialog.");
                    foreach (string section in new[] { "Contacts", "Zoom", "Autopilot", "Conflicts", "Log" })
                    {
                        var heading = (TextBlock)view.FindName(section + "Heading");
                        var icon = (System.Windows.Shapes.Path)view.FindName(section + "Icon");
                        var body = (TextBlock)view.FindName(section + "Text");
                        Assert.Equal(FontWeights.Bold, heading.FontWeight, section + " has a bold heading.");
                        Assert.True(icon.Data != null && icon.Width == 14, section + " has a small icon.");
                        Assert.True(!string.IsNullOrWhiteSpace(body.Text), section + " has a short explanation.");
                    }

                    string guide = ((TextBlock)view.FindName("ZoomText")).Text;
                    Assert.True(guide.Contains("host or co-host") && guide.Contains("three or four"), "Help explains permissions and visible digits.");
                    Assert.True(((TextBlock)view.FindName("AutopilotText")).Text.Contains("10 seconds"), "Help states the scan interval.");
                    Assert.Equal("Assign ambiguous numbers to a contact manually.", ((TextBlock)view.FindName("ConflictsText")).Text,
                        "The conflict instructions use a single short sentence.");
                    Click((Button)view.FindName("CloseHelp"));

                    var source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
                    var f1 = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.F1)
                    {
                        RoutedEvent = Keyboard.PreviewKeyDownEvent
                    };
                    window.RaiseEvent(f1);
                    view = Dialog(window);
                    Assert.True(f1.Handled && view != null, "F1 opens help through the window keyboard handler.");
                    Assert.Equal(guide, ((TextBlock)view.FindName("ZoomText")).Text, "F1 and the menu open the same help.");
                    Click((Button)view.FindName("CloseHelp"));

                    var about = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Localize.Get("About")));
                    about.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    var aboutView = Dialog(window);
                    string aboutText = ((TextBlock)aboutView.FindName("ReleaseSummary")).Text;
                    Assert.True(aboutText.Contains("@mullewapp") && aboutText.Contains(Program.AppVersion.ToString()),
                        "About displays the developer handle and the installed version.");
                    Assert.True(window.Title.Contains(Program.AppVersion.ToString()), "The window title shows the installed version.");
                    var document = ((FlowDocumentScrollViewer)aboutView.FindName("NotesBody")).Document;
                    Assert.True(document.Blocks.Count > 1, "About includes the embedded release notes when offline.");
                    using (var license = new System.IO.StreamReader(typeof(Program).Assembly.GetManifestResourceStream("LICENSE")))
                    {
                        var paragraph = (System.Windows.Documents.Paragraph)document.Blocks.LastBlock;
                        Assert.Equal(license.ReadToEnd(), ((System.Windows.Documents.Run)paragraph.Inlines.FirstInline).Text,
                            "About shows the complete license included in the executable.");
                    }
                    Click((Button)aboutView.FindName("AcceptRelease"));
                }
                finally { window.Close(); }
            }
        }

        private static void FourDigitEditor()
        {
            Window window = Program.Load<Window>("Directory.xaml");
            try
            {
                var dialogs = new DialogHost(window);
                Contact saved = null;
                ContactEditor.Show(dialogs, null, contact => saved = contact);
                var view = Dialog(window);
                var digits = (TextBox)view.FindName("Suffix");
                ((TextBox)view.FindName("ContactName")).Text = "Ada Zimmer";
                digits.Text = "007";
                Click((Button)view.FindName("Save"));
                Assert.True(saved == null && ((TextBlock)view.FindName("Validation")).Visibility == Visibility.Visible,
                    "New contacts require four digits.");

                digits.Text = "0007";
                Click((Button)view.FindName("Save"));
                Assert.Equal("0007", saved.Suffix, "A new zero-prefixed suffix is stored as a string.");

                ContactEditor.Show(dialogs, new Contact("007", "Zoe Adler"), contact => saved = contact);
                Click((Button)Dialog(window).FindName("Save"));
                Assert.Equal("007", saved.Suffix, "Editing a legacy contact does not invent a fourth digit.");
            }
            finally { window.Close(); }
        }

        private static void ReadConflictNumber()
        {
            Window window = Program.Load<Window>("Directory.xaml");
            try
            {
                var windowHandle = new WindowInteropHelper(window).EnsureHandle();
                var scan = new ZoomParticipantScan { Status = "Mock participant list" };
                scan.Participants.Add(new ZoomParticipant(null, windowHandle, ZoomPhoneNumber.Read("49***007")));
                var contacts = new List<Contact> { new Contact("1007", "Ada Zimmer"), new Contact("2007", "Zoe Adler") };
                ZoomPhoneNumber result = ZoomPhoneNumber.Read("+49 (111) 1007");
                var panel = new ZoomConflictPanel(new DialogHost(window), contacts, _ => false,
                    (contact, participant, renameResult) => { }, _ => { }, _ => { },
                    read: () => scan, readOpenDialogNumber: _ => result);
                TestRunner.Wait(panel.Show());

                var view = Dialog(window);
                var numbers = (ListBox)view.FindName("ConflictNumbers");
                var button = (Button)view.FindName("ReadConflictNumber");
                var row = (ZoomConflictRow)numbers.SelectedItem;
                Assert.Equal("49***007", row.Number, "The selected conflict initially shows the mask.");
                Assert.True(button.IsEnabled && button.Visibility == Visibility.Visible, "The number can be read from an open dialog.");
                TestRunner.Wait(panel.ReadNumber());
                Assert.Equal("+49 (111) 1007", row.Number, "Show the complete number with its formatting.");
                Assert.Equal(row, (ZoomConflictRow)numbers.SelectedItem, "Reading the number keeps the selected conflict.");

                result = null;
                TestRunner.Wait(panel.ReadNumber());
                Assert.Equal("49***007", row.Number, "A missing Zoom number clears the prior revealed value.");
            }
            finally { window.Close(); }
        }

        private static FrameworkElement Dialog(Window window)
        {
            return (FrameworkElement)((ContentControl)window.FindName("DialogContent")).Content;
        }

        private static void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        private static void AssertOrder(ListBox list, params Contact[] contacts)
        {
            Assert.Sequence(contacts, list.Items.Cast<ContactRow>().Select(row => row.Contact), "Unexpected contact order.");
        }
    }
}
