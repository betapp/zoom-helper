# Zoom Phone Helper

The portable Windows app lives in `src/`. It uses C#, WPF/XAML, and .NET Framework. Zoom integration uses Windows UI Automation and Win32.

- `DirectoryWindow` coordinates the UI, `DialogHost` hosts dialogs, and `ContactStore` handles JSON profiles. The `Zoom*` classes handle matching and automation. `GitHubUpdate`, `UpdatePrompt`, and `UpdateInstaller` handle updates.
- Use English identifiers and file names. Prefer simple code and reuse existing logic.
- Put UI text in the five PO catalogs and keep `messages.pot` in sync. Use stable `msgctxt` keys with `Localize.Get` or `Localize.Format` in C# and `Loc.*` resources in XAML.
- Reuse the styles and Zoom blue in `Theme.xaml`. Show dialogs inside the main window.
