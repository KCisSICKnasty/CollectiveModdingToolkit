/*
 *
 * Collective Modding Toolkit
 * Copyright (C) 2024, 2025, 2026  wxMichael
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, see <https://www.gnu.org/licenses/>.
 *
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CollectiveModdingToolkit.Managers;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.Games;
using CollectiveModdingToolkit.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CollectiveModdingToolkit.ViewModels;

/// <summary>A checkbox for one kind of problem the scanner can report.</summary>
public sealed class ProblemToggle(ProblemType type)
{
	public ProblemType Type { get; } = type;

	public string Header { get; } = ProblemInfo.Describe(type);

	public bool IsEnabled
	{
		get => AppSettings.Current.IsProblemEnabled(Type);
		set => AppSettings.Current.SetProblemEnabled(Type, value);
	}
}

/// <summary>A checkbox for one junk file name or extension.</summary>
public sealed class JunkToggle(string pattern)
{
	// A single underscore in a header is an access key marker and gets hidden, so double it.
	public string Header { get; } = pattern.Replace("_", "__", StringComparison.Ordinal);

	public bool IsEnabled
	{
		get => AppSettings.Current.IsJunkEnabled(pattern);
		set => AppSettings.Current.SetJunkEnabled(pattern, value);
	}
}

/// <summary>A game or variant to choose in the settings.</summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
	public const int ScannerSection = 1;

	/// <summary>
	///     Problem types with no checkbox of their own: they are covered by another scan option,
	///     are not reported by the scanner, or cannot be switched off. Every other type must be in a list above.
	/// </summary>
	internal static readonly IReadOnlySet<ProblemType> NotToggleable = new HashSet<ProblemType>
	{
		ProblemType.Unknown, ProblemType.ScanError, ProblemType.UnexpectedFormat, ProblemType.JunkFile,
		ProblemType.LoosePrevis, ProblemType.AnimTextDataFolder, ProblemType.F4SEOverride,
		ProblemType.RaceSubgraphs, ProblemType.IncompatibleMod, ProblemType.BadModFile,
		ProblemType.WrongVersion, ProblemType.LimitExceeded, ProblemType.NoModManager,
		ProblemType.UnknownGameVersion, ProblemType.FileNotFound, ProblemType.Configuration,
	};

	private readonly IDialogService? _dialogs;

	private readonly IShellService _shell;
	private bool _syncing;

	public SettingsViewModel(IShellService shell, UpdateViewModel update, GameSession session,
		IDialogService? dialogs = null)
	{
		_shell = shell;
		_dialogs = dialogs;
		Update = update;
		Session = session;
		session.PropertyChanged += (_, _) => SyncGame();
		SyncGame();
	}

	/// <summary>Design-time only.</summary>
	public SettingsViewModel() : this(new ShellService(), new UpdateViewModel(), new GameSession())
	{
	}

	public static AppSettings Settings => AppSettings.Current;

	public UpdateViewModel Update { get; }

	public GameSession Session { get; }

	public IReadOnlyList<GameCatalog.Choice> GameChoices => GameCatalog.Choices;

	[ObservableProperty] public partial GameCatalog.Choice? SelectedGame { get; set; }

	[ObservableProperty] public partial IReadOnlyList<InstallChoice> InstallChoices { get; private set; } = [];

	[ObservableProperty] public partial InstallChoice? SelectedInstall { get; set; }

	/// <summary>Detect, the game itself, and each variant of the selected game.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<VariantChoice> VariantChoices { get; private set; } = [];

	[ObservableProperty] public partial VariantChoice? SelectedVariant { get; set; }

	/// <summary>Whether the selected game has any variants to choose between.</summary>
	[ObservableProperty]
	public partial bool HasVariants { get; private set; }

	/// <summary>Whether the selected install is a custom one that can be forgotten.</summary>
	[ObservableProperty]
	public partial bool CanForgetInstall { get; private set; }

	/// <summary>Why the last folder picked isn't usable, or empty.</summary>
	[ObservableProperty]
	public partial string InstallError { get; private set; } = string.Empty;

	/// <summary>What was loaded and why, such as "Fallout 4 London (DLCList.txt)".</summary>
	[ObservableProperty]
	public partial string DetectedGame { get; private set; } = string.Empty;

	/// <summary>The install path loaded.</summary>
	[ObservableProperty]
	public partial string DetectedInstall { get; private set; } = string.Empty;

	/// <summary>
	///     Whether the game and install can be changed: not while loading, and not for Mod Organizer, which names its
	///     own.
	/// </summary>
	[ObservableProperty]
	public partial bool CanChooseGame { get; private set; }

	[ObservableProperty] public partial bool CanChooseInstall { get; private set; }

	/// <summary>Index of the selected sub-tab. 0 is General, 1 is Scanner.</summary>
	[ObservableProperty]
	public partial int SelectedSection { get; set; }

	/// <summary>Kinds of problem reported on a texture itself.</summary>
	public IReadOnlyList<ProblemToggle> TextureProblems { get; } = Toggles(
		ProblemType.InvalidTexture, ProblemType.TextureCubemap, ProblemType.TextureDimensions,
		ProblemType.TextureMipmaps, ProblemType.TextureWrongFormat, ProblemType.TextureMissingChannel,
		ProblemType.TextureNonStandardFormat, ProblemType.TextureUnneededAlpha, ProblemType.TextureSwappedChannels,
		ProblemType.TextureIncompleteData, ProblemType.TextureExtraData, ProblemType.TextureName);

	/// <summary>Kinds of problem reported on any file, which no other scan option covers.</summary>
	public IReadOnlyList<ProblemToggle> FileProblems { get; } = Toggles(
		ProblemType.EmptyFile, ProblemType.FileCopy);

	/// <summary>File names reported as junk.</summary>
	public IReadOnlyList<JunkToggle> JunkNames { get; } =
		[.. Scanner.JunkFileNames.Select(static n => new JunkToggle(n))];

	/// <summary>File extensions reported as junk.</summary>
	public IReadOnlyList<JunkToggle> JunkExtensions { get; } =
		[.. Scanner.JunkFileExtensions.Select(static e => new JunkToggle(e))];

	/// <summary>Kinds of problem reported on a material or how it uses textures.</summary>
	public IReadOnlyList<ProblemToggle> MaterialProblems { get; } = Toggles(
		ProblemType.InvalidMaterial, ProblemType.MaterialNotMaterial,
		ProblemType.MaterialJson, ProblemType.MaterialWrongVersion, ProblemType.MaterialWrongExtension,
		ProblemType.MaterialLeftover, ProblemType.MaterialMissingTexture, ProblemType.MaterialTextureExtension,
		ProblemType.MaterialTextureNotDds, ProblemType.MaterialCubemap, ProblemType.MaterialWrongFormat,
		ProblemType.MaterialMissingChannel, ProblemType.MaterialNonStandardFormat,
		ProblemType.MaterialUnneededAlpha, ProblemType.MaterialMissingAlpha, ProblemType.MaterialSlotMismatch,
		ProblemType.MaterialBlendNoDecal, ProblemType.MaterialUnusedTexture,
		ProblemType.MaterialOptionMismatch, ProblemType.MaterialOptionConflict);

	/// <summary>Kinds of problem reported on a module.</summary>
	public IReadOnlyList<ProblemToggle> ModuleProblems { get; } = Toggles(
		ProblemType.InvalidModule, ProblemType.ModuleMissingMaster, ProblemType.ModuleInvalidWorkshopObject);

	/// <summary>Kinds of problem about archives, which no other scan option covers.</summary>
	public IReadOnlyList<ProblemToggle> ArchiveProblems { get; } = Toggles(
		ProblemType.InvalidArchive, ProblemType.InvalidArchiveName);

	internal IEnumerable<ProblemToggle> AllProblemToggles =>
		TextureProblems.Concat(FileProblems).Concat(MaterialProblems).Concat(ModuleProblems).Concat(ArchiveProblems);

	partial void OnSelectedGameChanged(GameCatalog.Choice? value)
	{
		// A different game has different installs, so go back to the first one found.
		if (!_syncing && value != null) _ = Session.SwitchGameAsync(value.Name);
	}

	partial void OnSelectedInstallChanged(InstallChoice? value)
	{
		if (_syncing || value == null) return;

		InstallError = string.Empty;

		var saved = value.Path == null
			? null
			: AppSettings.Current.CustomInstalls.FirstOrDefault(c => c.Matches(Session.GameName, value.Path));
		_ = Session.SwitchGameAsync(Session.GameName, saved != null ? saved.Variant : Session.GameVariant, value.Path);
	}

	partial void OnSelectedVariantChanged(VariantChoice? value)
	{
		if (!_syncing && value != null) _ = Session.SwitchGameAsync(Session.GameName, value.Name, Session.InstallPath);
	}

	/// <summary>Lets the user pick an install folder that wasn't found automatically.</summary>
	[RelayCommand]
	private async Task BrowseInstallAsync()
	{
		if (_dialogs == null) return;

		var definition = GameCatalog.Resolve(Session.GameName).Game;
		var path = await _dialogs.PickFolderAsync($"Choose the {definition.Name} folder", Session.InstallPath);
		if (path == null) return;

		path = Path.GetFullPath(path).TrimEnd('\\', '/');
		if (!InstallFinder.IsInstall(definition, path))
		{
			InstallError = $"{path} doesn't contain {definition.MainExe}.";
			return;
		}

		InstallError = string.Empty;
		await Session.SwitchGameAsync(Session.GameName, Session.GameVariant, path);
	}

	/// <summary>Removes the selected custom install and goes back to automatic.</summary>
	[RelayCommand]
	private async Task ForgetInstallAsync()
	{
		if (Session.InstallPath is not { } path) return;

		AppSettings.Current.ForgetInstall(Session.GameName, path);
		InstallError = string.Empty;
		await Session.SwitchGameAsync(Session.GameName, Session.GameVariant);
	}

	/// <summary>
	///     Shows the session's game and installs. Runs on every session change, so loads and failed switches both land
	///     here.
	/// </summary>
	private void SyncGame()
	{
		_syncing = true;
		try
		{
			// Launching via Mod Organizer overrides and disables settings
			var loaded = Session is { ModManager: ModOrganizer, Game: { } g } ? g : null;
			var gameName = loaded?.Detection.Profile.Definition.Name ?? Session.GameName;
			var gameVariant = loaded == null ? Session.GameVariant : loaded.Detection.Profile.Variant?.Name;
			var installPath = loaded == null ? Session.InstallPath : loaded.GamePath;

			SelectedGame = GameChoices.FirstOrDefault(c =>
				c.Name.Equals(gameName, StringComparison.OrdinalIgnoreCase));
			var definition = GameCatalog.Resolve(gameName).Game;
			var variants = GameCatalog.VariantsOf(definition).ToList();
			VariantChoice detect = new(null, "Detect automatically");
			VariantChoices =
			[
				detect,
				new VariantChoice(GameCatalog.NoVariant, definition.Name),
				.. variants.Select(v => new VariantChoice(v.Name, v.Name)),
			];
			var variantName = loaded != null ? gameVariant ?? GameCatalog.NoVariant : gameVariant;
			SelectedVariant = VariantChoices.FirstOrDefault(c =>
				c.Name != null && c.Name.Equals(variantName, StringComparison.OrdinalIgnoreCase)) ?? detect;
			HasVariants = variants.Count > 0;

			InstallChoice automatic = new(null, "Automatic");
			List<InstallChoice> installChoices =
			[
				automatic,
				.. Session.Installs.Select(i => new InstallChoice(i.Path,
					i.Store == GameStore.Custom ? $"Manual: {i.Path}" : $"{i.Store}: {i.Path}")),
			];
			if (loaded != null && !installChoices.Any(c =>
				    c.Path != null && c.Path.Equals(installPath, StringComparison.OrdinalIgnoreCase)))
				installChoices.Add(new InstallChoice(installPath, $"Mod Organizer: {installPath}"));

			InstallChoices = installChoices;
			SelectedInstall = InstallChoices.FirstOrDefault(c =>
				c.Path != null &&
				c.Path.Equals(installPath, StringComparison.OrdinalIgnoreCase)) ?? automatic;

			var detection = Session.Game?.Detection;
			DetectedGame = detection == null
				? Session.NoInstall
					? $"No {gameName} install was found. Make sure you've run the game at least once, or launch from your mod manager (if using Mod Organizer 2). You may need to choose a different game or install folder below."
					: "Loading..."
				: detection.Detail == null
					? detection.Profile.Name
					: $"{detection.Profile.Name} ({detection.Detail})";
			if (loaded != null) DetectedGame += " (set by Mod Organizer 2)";

			var loadedPath = Session.Game?.GamePath;
			DetectedInstall = SelectedInstall != automatic
				? SelectedInstall.Label
				: loadedPath == null
					? string.Empty
					: installChoices.FirstOrDefault(c =>
						  c.Path != null && c.Path.Equals(loadedPath, StringComparison.OrdinalIgnoreCase))?.Label ??
					  loadedPath;

			CanChooseGame = Session is { CanRefresh: true, ModManager: not ModOrganizer };
			CanChooseInstall = CanChooseGame;
			CanForgetInstall = CanChooseGame && SelectedInstall?.Path is { } selected && Session.Installs.Any(i =>
				i.Store == GameStore.Custom && i.Path.Equals(selected, StringComparison.OrdinalIgnoreCase));
		}
		finally
		{
			_syncing = false;
		}
	}

	private static List<ProblemToggle> Toggles(params ProblemType[] types) =>
		[.. types.Select(static t => new ProblemToggle(t))];

	[RelayCommand]
	private void ShowLogFile() => _shell.Reveal(AppPaths.LogFile);

	[RelayCommand]
	private void ShowSettingsFile() => _shell.Reveal(AppPaths.SettingsFile);

	/// <summary>An install to choose. A null path means whichever is found first.</summary>
	public sealed record InstallChoice(string? Path, string Label);

	/// <summary>A variant setting to choose. A null name means detect it.</summary>
	public sealed record VariantChoice(string? Name, string Label);
}
