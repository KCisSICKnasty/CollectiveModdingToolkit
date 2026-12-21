# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

Versions have two numbers, `FEATURE.FIX` (e.g. `1.0`, `1.1`, `2.0`):

- **FEATURE** increases for a release that adds or changes functionality. FIX resets to 0.
- **FIX** increases for a release that only contains bug fixes.

Conventions:

- One `## [version] - YYYY-MM-DD` section per release, newest first, with unreleased work under `## [Unreleased]`.
- Group entries under `### Added`, `### Changed`, `### Deprecated`, `### Removed`, `### Fixed` or `### Security`.
- Entries are flat `-` bullets. Wrapped lines are indented two spaces. Prefix with the area when helpful (e.g. `Scanner: ...`).
- Version headings and the compare links at the bottom must match the `FileVersion` in the csproj. The release workflow reads this file.

## [Unreleased]

## [6.0] - 2026-12-21

### Added

- Support for Fallout 4 London, laying the groundwork for other games.
- Support for GOG, Epic, and Xbox versions of Fallout 4. This needs testing, as I don't own these versions myself.
- Support for manually choosing a game install path in Settings.
- Scanner: Module Issues option. Checks modules for invalid workshop objects and master issues (missing or out of order).
- Scanner: Report and fix cubemaps broken by Archive2. Extracting with Archive2 corrupts the DDS header.
- Scanner: Copy buttons for item lists opened from issue details.

### Changed

- Scanner: Display overall progress and improve per-step progress reporting.
- Scanner: Check Materials outside of the Materials folder.

### Fixed

- Scanner: Skip validating INIs for BaseNPCSwapper, which use different syntax.
- Scanner: Ignore invisible characters within INI comments.
- Scanner: Skip OpenAnimationReplacer JSONs for file type checks.

### Removed

- Scanner: Removed the old Settings button. Scan settings are in the Settings tab.

## [5.0] - 2026-12-11

### Added

- Overview: Detect Backported Archive2 Support System (BASS) and report when it's needed but missing
- Overview: Report when Display Scale is over 100% and DPI Scaling isn't configured on Fallout4.exe (with quick fix button)
- Scanner: Export > Save as HTML saves results as a standalone page mirroring the app.
- Scanner: Export > Copy for Discord copies currently-visible results in Discord Markdown format.
- Scanner: Modding Best Practices: Report when a material's normal, specular, or glow slot is empty but a matching texture exists next to the diffuse.
- Scanner: Modding Best Practices: Report materials where Glowmap, Environment Mapping, or Grayscale to Palette Color is enabled without its texture, or its texture is set while the option is disabled.
- Scanner: Material Issues: Report materials with both Glowmap and Environment Mapping enabled.
- Scanner: Report syntax errors in INI and TOML settings files
- Scanner: Mod Settings: Report Buffout4's ArchiveLimit option being enabled
- Scanner: Game Settings: Report invalid file encoding
- Scanner: Game Settings: Use Bethini Pie's settings data for default INI value fallbacks. Thanks DoubleYou for this excellent resource!
- Scanner: Game Settings: Report precombines or previs being disabled
- Scanner: Game Settings: Report bUsePreCreatedSCOL being disabled
- Scanner: Game Settings: Report improper bInvalidateOlderFiles and sResourceDataDirsFinal
- Scanner: Game Settings: Report NVFlex enabled without Weapon Debris Crash Fix
- Scanner: Game Settings: Report iGrassCellRadius not set based on uGridsToLoad
- Scanner: Game Settings: Report Pipboy constraints not matching resolution
- Scanner: Known Broken Mod Files: Report HUDCaps' CapsWidget.pex and suggest to download the fix

### Changed

- Scanner: A Refresh is triggered at scan start to pick up any mod changes
- Scanner: Whitelisted some known intentional oddities with materials and textures
- Scanner: Junk Files now reports for .disable extension

### Fixed

- Scanner: Don't report missing alpha channels for BGEM
- About: Enable the GitHub link buttons

## [4.0] - 2026-11-29

### Added

- Scanner: Material Issues option in scan settings.
- Scanner: Report when a material uses Alpha Blending but isn't flagged as Decal. Thanks to DoubleYou and Glitchfinder for the info!
- Scanner: Modding Best Practices: Report when a normal map's red and green channels look swapped. This can happen when editing a legacy ATI2 texture. Thanks to Alundra for sharing this info!
- Scanner: View Texture button for DDS problems.
- Scanner: More granular scan options in the Settings tab.
- Scanner: Detect BC1 textures that use punch-through alpha.
- Scanner: Accidental copies (e.g. "file - Copy.nif") are now detected for every file type, not only textures.

### Changed

- Scanner: Moved tab up; after Overview.
- Scanner: Scan options moved to the Settings tab.
- Scanner: Empty files and accidental copies are reported under Junk Files. The Empty Files option was removed.
- Scanner: Modding Best Practices only report on textures and materials when Texture Issues or Material Issues is also enabled, and Material Issues alone reports only errors.
- Scanner: Empty materials are reported as empty files instead of a separate Empty Material problem.
- Scanner: Texture and Material problems are grouped by their specific kind.
- Scanner: Material checks no longer repeat texture format problems the texture check already reports.

### Fixed

- Scanner: Skip archived files overridden by a later file
- Scanner: Skip F4SE script name checks on Fallout4 - Misc.ba2

## [3.1] - 2026-11-23

### Added

- Materials: List and open materials inside the BA2 archives the game loads. Archived materials are saved as a copy with Save As or Save to Overwrite.
- Scanner: Edit Material button for materials inside BA2 archives.

### Changed

- Scanner: Archives the game doesn't load are no longer read for problems. Their names are still checked.

### Fixed

- Archives and plugins are now tracked in load order, so the last loaded archive wins when two hold the same file. They were inadvertently loaded in alphabetical order prior.

## [3.0] - 2026-11-23

### Added

- Materials: New tab to browse, edit, and save BGSM/BGEM files.
- Scanner: Check materials for format, extension, and texture problems.
- Scanner: Texture format issues now state why a format is wrong or not ideal.
- Scanner: Report empty (0 byte) files.
- Scanner: Modding Best Practices option: things that aren't necessarily problems, but could be improved.
- Scanner: Options to check base game, DLC, and CC files.

### Changed

- Scanner: Issue details pane is resizable.
- Scanner: Speculative and informational options are off by default.
- Scanner: Texture format and naming suggestions (e.g. unneeded alpha) are only reported with Best Practices enabled.
- UI: Switched fonts to Fira Sans/Mono.

### Fixed

- MO2: Cache folder listings when resolving file origins for much better performance.

## [2.1] - 2026-11-18

### Fixed

- Mod manager is no longer lost (shown as "Not Found") after Refresh or Patch All.

## [2.0] - 2026-11-18

### Added

- Scanner: Read BA2 archive contents.
- Scanner: Texture Issues: Report invalid DDS headers, dimensions, cubemaps, etc.
- Scanner: Verify F4SE script overrides against CRCs for the game version.
- Scanner: "Open Path" issue action to open a file's location.

### Changed

- Scanner: AnimTextData issues are now Medium severity. This still needs data and testing.

### Fixed

- Scanner: Show stage-relative or full paths instead of `..` traversals.
- Scanner: Settings tooltip text is no longer clipped.

## [1.0] - 2026-11-14

### Added

- Features are now roughly equivalent to the old Python app, with some improvements.
- Anniversary Edition support
- Downgrader: Switch Fallout 4 and Creation Kit between Old-Gen, Next-Gen, and Anniversary Edition.
- F4SE plugin version detection.
- Overview: Issues panel which lists basic setup issues such as mismatched game and F4SE versions.
- Overview: Address Library in Binaries.
- Vortex support: Files are mapped to their source mod using Vortex's deployment manifests.
- File origin detection for Vortex and Mod Organizer 2: archives, plugins, and F4SE DLLs now show whether they come from a mod, MO2's Overwrite folder, or the game folder.
- Update check via Nexus API (can be disabled)
- Settings: log level, update check, and buttons to show the log and settings files. Settings are saved automatically.
- A log file (`cm-toolkit.log`) and settings (`settings.json`) in `%LOCALAPPDATA%\CollectiveModdingToolkit`.
- Archives, F4SE: "Source" column and a button to show the file in Explorer.
- Archives: Show a patch summary, failure reasons, and refresh Overview after patching.

### Fixed

- A missing plugins.txt, Fallout4.ccc, INI file or Data folder, or an unrecognised game version, no longer stops the app.
- Overview: `Fallout4 - Nvflex.ba2` was never counted because the NVFlex setting was read from the wrong INI.
- Overview: Fixed counts for Unknown & Unreadable.
- Overview: Improved PC hardware detection.
- F4SE: Handle a missing plugins folder.
- F4SE: Plugins that use Address Library or signatures are marked as working across versions of that edition.
- F4SE: Plugins that only export `F4SEPlugin_Preload` are recognised.
- MO2: Detection of F4SE plugin DLLs.
- MO2: Support "Use profile-specific Game INI Files".

### Removed

- Modules tab placeholder. It will return when functional.

[4.0]: https://github.com/wxMichael/CollectiveModdingToolkit/releases/tag/v4.0
[3.1]: https://github.com/wxMichael/CollectiveModdingToolkit/releases/tag/v3.1
[3.0]: https://github.com/wxMichael/CollectiveModdingToolkit/releases/tag/v3.0
[2.1]: https://github.com/wxMichael/CollectiveModdingToolkit/releases/tag/v2.1
[2.0]: https://github.com/wxMichael/CollectiveModdingToolkit/releases/tag/v2.0
[1.0]: https://github.com/wxMichael/CollectiveModdingToolkit/releases/tag/v1.0
[Unreleased]: https://github.com/wxMichael/CollectiveModdingToolkit/commits/main
