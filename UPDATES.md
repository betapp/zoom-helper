# Portable updates

Zoom Phone Helper checks the latest stable release from the configured [GitHub project](https://github.com/betapp/zoom-phone-helper) in the background on startup. A change to the first or second version number opens the update dialog. Changes to the third or fourth number show a notice that opens the same dialog when selected. **Check for updates** opens the dialog whenever an update is available. Include `<!-- zoom-helper:important -->` in the release notes to open the dialog on startup for an urgent patch.

The dialog shows the available version and release notes. Choose **Update** to download and verify the EXE. An animated progress bar stays visible while the helper downloads the file and prepares to restart. The download has a 45-second total limit, and the helper waits up to 30 seconds for an active Zoom rename. If either step times out, the app stays open so you can retry the update. After preparation, the helper saves the window size and closes normally. A separate process installs the update and restarts the helper. [GitHub Releases API](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)

About displays the installed version and the latest release notes. Update `EmbeddedReleaseNotes` in the language catalogs before building a release so the notes remain readable offline.

## Release files and verification

- Publish the standalone `Zoom-Phone-Helper.exe` as the release asset. Use a four-part numeric tag such as `v2.10.10.0` that matches the EXE's file version. Builds that still use the old repository URL need a manual install from [GitHub Releases](https://github.com/betapp/zoom-phone-helper/releases) to resume automatic updates.
- The configured GitHub repository is the update source. It must allow public access for the helper to retrieve updates without GitHub credentials. The helper uses HTTPS, checks the download against the asset size and SHA-256 digest from GitHub, and verifies the EXE version before replacing the app. [GitHub release asset metadata](https://docs.github.com/en/rest/releases/assets#get-a-release-asset)
- The installer waits for the old process and uses the existing single-instance lock before replacing the EXE. The previous executable is saved as `.zoom-helper-update/Previous.exe` in the program folder. If the new process exits before its window is ready, the installer restores and restarts the previous EXE. If startup stalls with the new process still open, it displays the backup path.
- Profile files live beside the EXE and are outside the replacement process. Keep profile formats readable by the previous version so rollback can reuse the same data.

## Release tests

Use an isolated folder and test profiles. Check an up-to-date install, a newer release, a failed download, a hash mismatch, an EXE locked by another process, and a failed restart. Verify that profiles and the previous EXE are available after recovery.
