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
using System.Threading;
using System.Threading.Tasks;
using CollectiveModdingToolkit.Managers;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.Games;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CollectiveModdingToolkit.Services;

/// <summary>
///     Owns the detected PC, mod manager, and loaded <see cref="Models.Game" />, and shares them with the tab view
///     models. Raises <c>PropertyChanged</c> when a refresh replaces the game.
/// </summary>
public sealed partial class GameSession : ObservableObject
{
	private static readonly Lock ComputerLock = new();
	private static Task<Computer>? _sharedComputer;

	[ObservableProperty] public partial Computer? Computer { get; private set; }
	[ObservableProperty] public partial IModManager? ModManager { get; private set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NoInstall))]
	public partial Game? Game { get; private set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NoInstall))]
	public partial bool CanRefresh { get; private set; }

	/// <summary>Whether loading finished without finding an install of the chosen game.</summary>
	public bool NoInstall => CanRefresh && Game is null;

	/// <summary>
	///     The game the user chose (see <see cref="AppSettings.Game" />). <see cref="Game" /> says what was actually
	///     loaded, including its variant. Change it with <see cref="SwitchGameAsync" />.
	/// </summary>
	[ObservableProperty]
	public partial string GameName { get; private set; } =
		GameCatalog.Normalize(AppSettings.Current.Game, AppSettings.Current.GameVariant).Game;

	/// <summary>
	///     The variant the user chose: null to detect it, <see cref="GameCatalog.NoVariant" /> to use the game itself,
	///     or a variant's name.
	/// </summary>
	[ObservableProperty]
	public partial string? GameVariant { get; private set; } =
		GameCatalog.Normalize(AppSettings.Current.Game, AppSettings.Current.GameVariant).Variant;

	/// <summary>The install folder the user chose, or null to use the first one found.</summary>
	[ObservableProperty]
	public partial string? InstallPath { get; private set; } = AppSettings.Current.GameInstallPath;

	/// <summary>Every install of the loaded game found on this PC, for choosing between.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<GameInstall> Installs { get; private set; } = [];

	public async Task LoadAsync()
	{
		Log.Debug("Session: initial load started");
		var computerTask = LoadComputerAsync();
		try
		{
			var (modManager, game, installs) = await Task.Run(() =>
			{
				Log.Debug("Session: detecting mod manager");
				return CreateGame(GameName, GameVariant, InstallPath);
			});
			ModManager = modManager;
			Installs = installs;
			Game = game;
			CanRefresh = true;
			Log.Debug("Session: game loaded");
		}
		catch (Exception e)
		{
			Log.Error("Initial load failed", e);
			ReportLoadFailure(e);
			CanRefresh = true;
		}

		Log.Debug("Session: waiting for hardware detection");
		await computerTask;
		Log.Debug("Session: initial load finished");
	}

	/// <summary>
	///     Loads a game for the name chosen. A variant's name forces that variant; a game's name has the variant
	///     detected from the mod manager and the install.
	/// </summary>
	private static (IModManager Manager, Game? Game, IReadOnlyList<GameInstall> Installs) CreateGame(string name,
		string? variant, string? installPath)
	{
		var definition = GameCatalog.Resolve(name).Game;
		var selected = GameCatalog.VariantsOf(definition)
			.FirstOrDefault(v => v.Name.Equals(variant, StringComparison.OrdinalIgnoreCase));
		var forceBase = variant != null && selected == null &&
		                variant.Equals(GameCatalog.NoVariant, StringComparison.OrdinalIgnoreCase);

		// The manager is set up for the game itself; every variant shares its install and user-data folders.
		List<GameInstall> installs = [.. InstallFinder.Find(definition)];
		foreach (var saved in AppSettings.Current.CustomInstalls)
			if (saved.Game.Equals(name, StringComparison.OrdinalIgnoreCase) &&
			    !installs.Any(i => i.Path.Equals(saved.Path, StringComparison.OrdinalIgnoreCase)) &&
			    InstallFinder.IsInstall(definition, saved.Path))
				installs.Add(new GameInstall(definition, saved.Path, GameStore.Custom));

		if (installPath != null && !installs.Any(i => i.Path.Equals(installPath, StringComparison.OrdinalIgnoreCase)))
		{
			if (InstallFinder.IsInstall(definition, installPath))
			{
				installs.Add(new GameInstall(definition, installPath, GameStore.Custom));
			}
			else
			{
				Log.Warning(
					$"Session: the chosen install {installPath} isn't a {definition.Name} install, so it's being ignored");
				installPath = null;
			}
		}

		// With none chosen, use the first install known, which includes folders the user added by hand.
		installPath ??= installs.FirstOrDefault()?.Path;

		var manager = ModManagerDetector.Detect(new GameProfile(definition), installPath);
		Log.Debug($"Session: using {manager.AppName}");

		var detection = selected == null && !forceBase
			? VariantDetector.Detect(definition, manager, installPath: installPath)
			: new VariantDetection(
				selected == null ? new GameProfile(definition) : new GameProfile(definition, selected),
				manager.GamePath ?? installPath ?? installs.FirstOrDefault()?.Path, VariantSource.Selected);
		Log.Info(
			$"Session: {detection.Profile.Name} ({detection.Source}{(detection.Detail == null ? "" : $": {detection.Detail}")})");
		try
		{
			return (manager, new Game(manager, detection), installs);
		}
		catch (Exception e) when (e is DirectoryNotFoundException or FileNotFoundException)
		{
			// No install to load: the settings tab lets the user pick another game or folder.
			Log.Warning($"Session: no {definition.Name} install could be loaded: {e.Message}");
			return (manager, null, installs);
		}
	}

	/// <summary>
	///     When the chosen game has no install, looks for another game that does. Returns the original (empty) result
	///     if none is found.
	/// </summary>
	private static (IModManager Manager, Game? Game, IReadOnlyList<GameInstall> Installs, string Name, string? Variant,
		string? InstallPath) FindOtherGame(
			(IModManager Manager, Game? Game, IReadOnlyList<GameInstall> Installs) failed,
			string name)
	{
		foreach (var other in GameCatalog.Games.Where(g => !g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
		{
			var path = InstallFinder.Find(other).FirstOrDefault()?.Path ??
			           AppSettings.Current.CustomInstalls
				           .FirstOrDefault(c => c.Game.Equals(other.Name, StringComparison.OrdinalIgnoreCase) &&
				                                InstallFinder.IsInstall(other, c.Path))?.Path;
			if (path == null) continue;

			var result = CreateGame(other.Name, null, path);
			if (result.Game == null) continue;

			Log.Info($"Session: {name} wasn't found, so {other.Name} at {path} was loaded instead");
			return (result.Manager, result.Game, result.Installs, other.Name, null, path);
		}

		return (failed.Manager, null, failed.Installs, name, AppSettings.Current.GameVariant, null);
	}

	private static Task<Computer> GetSharedComputer()
	{
		lock (ComputerLock)
		{
			if (_sharedComputer is null || _sharedComputer.IsFaulted || _sharedComputer.IsCanceled)
				_sharedComputer = Task.Run(static () => new Computer());
			return _sharedComputer;
		}
	}

	private async Task LoadComputerAsync()
	{
		try
		{
			Log.Debug("Session: detecting hardware");
			Computer = await GetSharedComputer();
		}
		catch (Exception e)
		{
			Log.Error("Hardware detection failed", e);
			ErrorReporter.Current.Critical(e.GetType(), e.ToString());
		}
	}

	/// <summary>Reloads the current game (and mod manager state) off the UI thread, then swaps it in.</summary>
	public Task RefreshAsync() => ReloadAsync(GameName, GameVariant, InstallPath);

	/// <summary>
	///     Switches to another game, variant or install and loads it, remembering the choice once it loads.
	///     Does nothing while a load is already running.
	/// </summary>
	/// <param name="variant">Null to detect the variant, <see cref="GameCatalog.NoVariant" />, or a variant's name.</param>
	/// <param name="installPath">The install to use, or null for the first one found.</param>
	public Task SwitchGameAsync(string gameName, string? variant = null, string? installPath = null)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(gameName);
		return ReloadAsync(gameName, variant, installPath);
	}

	private async Task ReloadAsync(string gameName, string? variant, string? installPath)
	{
		if (!CanRefresh) return;

		CanRefresh = false;
		var computerTask = Computer is null ? LoadComputerAsync() : Task.CompletedTask;
		try
		{
			// A fresh manager per load. The previous one may still be in use by a running scan or the old Game.
			var (modManager, game, installs) = await Task.Run(() => CreateGame(gameName, variant, installPath));
			GameName = gameName;
			GameVariant = variant;
			InstallPath = installPath;
			AppSettings.Current.Game = gameName;
			AppSettings.Current.GameVariant = variant;
			AppSettings.Current.GameInstallPath = installPath;
			if (installPath != null && installs.Any(i =>
				    i.Store == GameStore.Custom && i.Path.Equals(installPath, StringComparison.OrdinalIgnoreCase)))
				AppSettings.Current.RememberInstall(gameName, variant, installPath);

			ModManager = modManager;
			Installs = installs;
			Game = game;
			CanRefresh = true;
		}
		catch (Exception e)
		{
			Log.Error("Refresh failed", e);
			ReportLoadFailure(e);
			CanRefresh = true;
		}

		await computerTask;
	}

	private static void ReportLoadFailure(Exception e) =>
		ErrorReporter.Current.Critical(e.GetType(),
			e is DirectoryNotFoundException or FileNotFoundException ? e.Message : e.ToString());
}
