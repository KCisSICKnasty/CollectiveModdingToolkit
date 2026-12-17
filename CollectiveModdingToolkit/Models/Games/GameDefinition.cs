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

namespace CollectiveModdingToolkit.Models.Games;

/// <summary>
///     A game's static facts, loaded from <c>Assets/Games/*.json</c>.
///     A separate game (own exe, user data folder, or plugin format) gets its own definition;
///     <see cref="Family" /> groups games that share rules.
/// </summary>
public sealed record GameDefinition(
	string Id,
	string Name,
	string Family,
	string MainExe,
	string UserDataFolder,
	IReadOnlyList<string> ManagerGameNames,
	IReadOnlyList<string> BaseMasters,
	IReadOnlyList<string> DlcMasters,
	string? CccFile,
	GameStoreIds? Stores = null,
	IReadOnlyList<string>? Features = null);

/// <summary>Names of the optional things a game supports. The app hides tabs for the ones a game lacks.</summary>
public static class GameFeature
{
	/// <summary>F4SE, SKSE and the like: the tab listing script extender plugins.</summary>
	public const string ScriptExtender = "scriptExtender";

	/// <summary>BA2 archives: the Archives tab and the archive checks.</summary>
	public const string Ba2 = "ba2";

	/// <summary>BGSM/BGEM materials: the Materials tab and the material checks.</summary>
	public const string Materials = "materials";

	/// <summary>Patching the game to an older version.</summary>
	public const string Downgrader = "downgrader";
}

/// <summary>The ids each store uses for a game. Epic and Xbox installs are found by exe name instead.</summary>
public sealed record GameStoreIds(int? SteamAppId, string? GogGameId, string? BethesdaRegistryKey);

/// <summary>
///     Content layered over a game's install (same exe and user data folders), such as a total conversion.
///     Merged with its parent by <see cref="GameProfile" />.
/// </summary>
/// <param name="MarkerFiles">Data files whose presence means the variant's content is installed.</param>
/// <param name="AddedMasters">Plugins the variant always enables, loaded after the game's DLC.</param>
/// <param name="DlcListEntries">Plugins in DLCList.txt that activate the variant.</param>
/// <param name="RequiredGameVersions">Game versions (see <c>GameVersion</c>) the variant runs on. Null means any.</param>
/// <param name="IniDefaults">
///     INI files in <c>Assets/Games/defaults/&lt;id&gt;</c> whose values replace the game's
///     defaults.
/// </param>
public sealed record VariantDefinition(
	string Id,
	string Name,
	string Parent,
	IReadOnlyList<string>? ManagerGameNames = null,
	IReadOnlyList<string>? MarkerFiles = null,
	IReadOnlyList<string>? AddedMasters = null,
	IReadOnlyList<string>? DlcListEntries = null,
	IReadOnlyList<string>? RequiredGameVersions = null,
	IReadOnlyList<string>? IniDefaults = null);

/// <summary>A <see cref="GameDefinition" /> with an optional <see cref="VariantDefinition" /> applied.</summary>
public sealed class GameProfile
{
	public GameProfile(GameDefinition definition, VariantDefinition? variant = null)
	{
		if (variant != null && !variant.Parent.Equals(definition.Id, StringComparison.OrdinalIgnoreCase))
			throw new ArgumentException($"Variant {variant.Id} belongs to {variant.Parent}, not {definition.Id}.");

		Definition = definition;
		Variant = variant;
	}

	public GameDefinition Definition { get; }
	public VariantDefinition? Variant { get; }

	public string Name => Variant?.Name ?? Definition.Name;
	public string MainExe => Definition.MainExe;

	/// <summary>Folder name under Documents\My Games and AppData\Local that holds the game's INIs and plugins.txt.</summary>
	public string UserDataFolder => Definition.UserDataFolder;

	public string DocumentsPath => Path.Combine(Computer.Documents, "My Games", UserDataFolder);
	public string AppDataPath => Path.Combine(Computer.AppDataLocal, UserDataFolder);
	public string PluginsTxtPath => Path.Combine(AppDataPath, "plugins.txt");

	/// <summary>Names the mod managers call this game (MO2's <c>gameName</c>).</summary>
	public IEnumerable<string> ManagerGameNames =>
		Definition.ManagerGameNames.Concat(Variant?.ManagerGameNames ?? []);

	/// <summary>Plugins that are always enabled and make up the game itself, in load order.</summary>
	public IEnumerable<string> BaseMasters => Definition.BaseMasters.Concat(Variant?.AddedMasters ?? []);

	public IReadOnlyList<string> DlcMasters => Definition.DlcMasters;

	/// <summary>Every plugin the game has enabled by default, before plugins.txt and the .ccc.</summary>
	public IEnumerable<string> AllMasters =>
		Definition.BaseMasters.Concat(DlcMasters).Concat(Variant?.AddedMasters ?? []);

	/// <summary>DLCList.txt, which the game reads to find the plugins that are enabled as DLC.</summary>
	public string DlcListPath => Path.Combine(AppDataPath, "DLCList.txt");

	/// <summary>Game versions the profile runs on, or empty for any.</summary>
	public IReadOnlyList<string> RequiredGameVersions => Variant?.RequiredGameVersions ?? [];

	public string? CccFile => Definition.CccFile;

	/// <summary>Whether the game supports a <see cref="GameFeature" />.</summary>
	public bool Has(string feature) =>
		Definition.Features?.Contains(feature, StringComparer.OrdinalIgnoreCase) == true;

	/// <summary>Whether a plugin (or archive base name) belongs to the base game rather than DLC.</summary>
	public bool IsBaseGameName(string name) => BaseMasters.Any(m => SameStem(m, name));

	/// <summary>Whether a plugin (or archive base name) is one of the DLC masters.</summary>
	public bool IsDLCName(string name) => DlcMasters.Any(m => SameStem(m, name));

	private static bool SameStem(string a, string b) =>
		Path.GetFileNameWithoutExtension(a).Equals(Path.GetFileNameWithoutExtension(b),
			StringComparison.OrdinalIgnoreCase);
}
