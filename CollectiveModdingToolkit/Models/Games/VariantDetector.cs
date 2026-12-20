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
using CollectiveModdingToolkit.Managers;
using CollectiveModdingToolkit.Services;

namespace CollectiveModdingToolkit.Models.Games;

/// <summary>What decided which variant of a game is being modded.</summary>
public enum VariantSource
{
	/// <summary>No variant applies; this is the game itself.</summary>
	None,

	/// <summary>The user chose the variant.</summary>
	Selected,

	/// <summary>The mod manager's instance is for the variant (MO2's <c>gameName</c>).</summary>
	Manager,

	/// <summary>The variant is listed in DLCList.txt.</summary>
	DlcList,

	/// <summary>The variant's files are in the (virtual) Data folder.</summary>
	MarkerFile,
}

/// <summary>The profile to load and how it was decided. <see cref="Note" /> is set when signals disagreed.</summary>
public sealed record VariantDetection(
	GameProfile Profile,
	string? GamePath,
	VariantSource Source,
	string? Detail = null,
	string? Note = null);

/// <summary>
///     Works out which variant of a game is active. In order: the mod manager's declared game, then DLCList.txt
///     (without MO2, which has its own view of the game), then the variant's files in the manager's view of Data.
///     Variant files that are installed but not activated leave the game as itself and add a note.
/// </summary>
public static class VariantDetector
{
	/// <param name="dlcListPath">DLCList.txt to read, for tests. Defaults to the game's own.</param>
	/// <param name="installPath">The install the user chose, used when the mod manager doesn't name one.</param>
	public static VariantDetection Detect(GameDefinition game, IModManager manager, string? dlcListPath = null,
		string? installPath = null) =>
		Detect(game, manager, GameCatalog.VariantsOf(game).ToList(), dlcListPath, installPath);

	internal static VariantDetection Detect(GameDefinition game, IModManager manager,
		IReadOnlyList<VariantDefinition> variants, string? dlcListPath, string? installPath = null)
	{
		var gamePath = manager.GamePath ?? installPath ?? InstallFinder.FindPath(game);
		var baseProfile = new GameProfile(game);

		if (manager.GameName is { } managerGame &&
		    variants.FirstOrDefault(v => v.ManagerGameNames?.Contains(managerGame, StringComparer.OrdinalIgnoreCase) ==
		                                 true) is { } declared)
			return Found(declared, VariantSource.Manager, $"{manager.AppName} instance \"{managerGame}\"");

		var dlcList = manager is ModOrganizer ? [] : ReadLines(dlcListPath ?? baseProfile.DlcListPath);
		foreach (var variant in variants)
			if (variant.DlcListEntries?.FirstOrDefault(e => dlcList.Contains(e, StringComparer.OrdinalIgnoreCase)) is
			    { } entry)
				return Found(variant, VariantSource.DlcList, $"{entry} in DLCList.txt");

		foreach (var variant in variants)
			if (FindMarker(variant, manager, gamePath) is { } marker)
				// Without a manager, files in the game folder only count once DLCList.txt activates them.
				return manager is Unmanaged
					? new VariantDetection(baseProfile, gamePath, VariantSource.None, null,
						$"{variant.Name} files ({marker}) are installed but {string.Join(", ", variant.DlcListEntries ?? [])} is not in DLCList.txt, so the game runs as {game.Name}.")
					: Found(variant, VariantSource.MarkerFile, $"{marker} found in the game's Data folder");

		return new VariantDetection(baseProfile, gamePath, VariantSource.None);

		VariantDetection Found(VariantDefinition variant, VariantSource source, string detail) =>
			new(new GameProfile(game, variant), gamePath, source, detail);
	}

	private static string? FindMarker(VariantDefinition variant, IModManager manager, string? gamePath)
	{
		if (gamePath == null) return null;

		return variant.MarkerFiles?.FirstOrDefault(m =>
			manager.Resolve(Path.Combine(gamePath, "Data", m)) != null);
	}

	private static List<string> ReadLines(string path)
	{
		try
		{
			return File.Exists(path)
				? [.. File.ReadAllLines(path).Select(static l => l.Trim()).Where(static l => l.Length > 0)]
				: [];
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			Log.Warning($"Unable to read {path}: {e.Message}");
			return [];
		}
	}
}
