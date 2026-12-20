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
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CollectiveModdingToolkit.Services;
using Microsoft.Win32;

namespace CollectiveModdingToolkit.Models.Games;

/// <summary>Where an install came from.</summary>
public enum GameStore
{
	Steam,
	GOG,
	Epic,
	Xbox,

	/// <summary>The Bethesda Softworks registry key, written by Steam and the old Bethesda launcher.</summary>
	Bethesda,

	/// <summary>A folder the user chose.</summary>
	Custom,
}

/// <summary>A game folder that was found, and which store says it's there.</summary>
public sealed record GameInstall(GameDefinition Definition, string Path, GameStore Store);

/// <summary>
///     Finds every install of a game on this PC. Each store is asked separately, because one registry key can only
///     point at one install. Only folders that contain the game's exe are returned, so installer staging folders
///     are ignored.
/// </summary>
public static partial class InstallFinder
{
	/// <summary>The first install <see cref="Find" /> returns, or null if there is none.</summary>
	/// <summary>Whether a folder holds the game, judged by its exe.</summary>
	public static bool IsInstall(GameDefinition game, string path) =>
		File.Exists(Path.Combine(path, game.MainExe));

	public static string? FindPath(GameDefinition game) => Find(game).FirstOrDefault()?.Path;

	/// <returns>Distinct installs, in the order Steam, GOG, Epic, Xbox, Bethesda registry.</returns>
	public static IReadOnlyList<GameInstall> Find(GameDefinition game)
	{
		List<GameInstall> found = [];
		HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

		AddAll(GameStore.Steam, FindSteam(game));
		AddAll(GameStore.GOG, FindGog(game));
		AddAll(GameStore.Epic, FindEpic(game));
		AddAll(GameStore.Xbox, FindXbox(game));
		AddAll(GameStore.Bethesda, FindBethesdaRegistry(game));

		foreach (var install in found) Log.Debug($"Install: {game.Name} at {install.Path} ({install.Store})");
		return found;

		void AddAll(GameStore store, IEnumerable<string> paths)
		{
			foreach (var path in paths)
			{
				var normalized = Normalize(path);
				if (normalized != null && File.Exists(Path.Combine(normalized, game.MainExe)) &&
				    seen.Add(normalized))
					found.Add(new GameInstall(game, normalized, store));
			}
		}
	}

	private static string? Normalize(string? path)
	{
		if (string.IsNullOrWhiteSpace(path)) return null;

		try
		{
			return Path.GetFullPath(path.Trim()).TrimEnd('\\', '/');
		}
		catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
		{
			return null;
		}
	}

	private static string? ReadRegistry(RegistryHive hive, string subKey, string name)
	{
		try
		{
			using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
			using var key = baseKey.OpenSubKey(subKey);
			return key?.GetValue(name)?.ToString();
		}
		catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
		{
			return null;
		}
	}

	// ---- Steam ----

	// Key/value pairs of Valve's text format ("key" "value"); nesting isn't needed for the files read here.
	[GeneratedRegex("\"(?<key>[^\"]+)\"\\s+\"(?<value>[^\"]*)\"")]
	private static partial Regex VdfPairRegex();

	private static IEnumerable<string> FindSteam(GameDefinition game)
	{
		if (game.Stores?.SteamAppId is not { } appId) yield break;

		var steamRoot = ReadRegistry(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath") ??
		                ReadRegistry(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
		if (steamRoot == null) yield break;

		List<string> libraries = [steamRoot];
		var librariesFile = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
		if (TryReadText(librariesFile, out var text))
			libraries.AddRange(VdfPairRegex().Matches(text)
				.Where(static m => m.Groups["key"].Value == "path")
				.Select(static m => m.Groups["value"].Value.Replace(@"\\", @"\")));

		foreach (var library in libraries)
		{
			var manifest = Path.Combine(library, "steamapps", $"appmanifest_{appId}.acf");
			if (!TryReadText(manifest, out var manifestText)) continue;

			var installDir = VdfPairRegex().Matches(manifestText)
				.FirstOrDefault(static m => m.Groups["key"].Value == "installdir")?.Groups["value"].Value;
			if (!string.IsNullOrEmpty(installDir))
				yield return Path.Combine(library, "steamapps", "common", installDir);
		}
	}

	// ---- GOG ----

	private static IEnumerable<string> FindGog(GameDefinition game)
	{
		if (game.Stores?.GogGameId is not { } id) yield break;

		if (ReadRegistry(RegistryHive.LocalMachine, $@"SOFTWARE\WOW6432Node\GOG.com\Games\{id}", "path") is { } path)
			yield return path;
	}

	// ---- Epic ----

	private static IEnumerable<string> FindEpic(GameDefinition game)
	{
		var manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
			"Epic", "EpicGamesLauncher", "Data", "Manifests");
		if (!Directory.Exists(manifests)) yield break;

		// Epic's app names aren't documented, so installs are matched by the exe they launch.
		foreach (var file in Directory.EnumerateFiles(manifests, "*.item"))
		{
			string? location = null;
			try
			{
				using var doc = JsonDocument.Parse(File.ReadAllText(file));
				var root = doc.RootElement;
				if (root.TryGetProperty("LaunchExecutable", out var exe) &&
				    string.Equals(Path.GetFileName(exe.GetString()), game.MainExe,
					    StringComparison.OrdinalIgnoreCase) &&
				    root.TryGetProperty("InstallLocation", out var folder))
					location = folder.GetString();
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
			{
				Log.Debug($"Install: skipped Epic manifest {file}: {e.Message}");
			}

			if (location != null) yield return location;
		}
	}

	// ---- Xbox / Microsoft Store ----

	private static IEnumerable<string> FindXbox(GameDefinition game)
	{
		foreach (var drive in DriveInfo.GetDrives().Where(static d => d is { DriveType: DriveType.Fixed, IsReady: true }))
		{
			var root = Path.Combine(drive.RootDirectory.FullName, GetXboxFolderName(drive.RootDirectory.FullName));
			if (!Directory.Exists(root)) continue;

			// Each game is <root>\<Title>\Content.
			IEnumerable<string> titles;
			try
			{
				titles = Directory.GetDirectories(root);
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException)
			{
				continue;
			}

			foreach (var title in titles) yield return Path.Combine(title, "Content");
		}
	}

	/// <summary>The games folder named by a drive's .GamingRoot file ("RGBX" then a UTF-16 path), else "XboxGames".</summary>
	private static string GetXboxFolderName(string driveRoot)
	{
		const string fallback = "XboxGames";
		try
		{
			var bytes = File.ReadAllBytes(Path.Combine(driveRoot, ".GamingRoot"));
			if (bytes.Length > 8 && Encoding.ASCII.GetString(bytes, 0, 4) == "RGBX")
			{
				var name = Encoding.Unicode.GetString(bytes, 8, bytes.Length - 8).Trim('\0', '\\', ' ');
				if (name.Length > 0) return name;
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// No .GamingRoot means the default folder.
		}

		return fallback;
	}

	// ---- Bethesda registry ----

	private static IEnumerable<string> FindBethesdaRegistry(GameDefinition game)
	{
		if (game.Stores?.BethesdaRegistryKey is not { } key) yield break;

		if (ReadRegistry(RegistryHive.LocalMachine, $@"SOFTWARE\WOW6432Node\Bethesda Softworks\{key}",
			    "Installed Path") is
		    { } path)
			yield return path;
	}

	private static bool TryReadText(string path, out string text)
	{
		try
		{
			text = File.ReadAllText(path);
			return true;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			text = string.Empty;
			return false;
		}
	}
}
