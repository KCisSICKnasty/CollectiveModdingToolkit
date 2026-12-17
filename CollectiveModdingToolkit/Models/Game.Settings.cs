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
using System.Globalization;
using System.IO;
using System.Linq;
using CollectiveModdingToolkit.Services;

namespace CollectiveModdingToolkit.Models;

/// <summary>
///     The effective value of a setting and the file that decided it.
///     <see cref="Source" /> is null when no file sets it and the game's default applies.
/// </summary>
/// <param name="DefaultIni">The INI file the setting belongs in.</param>
/// <param name="Default">The game's default, if known.</param>
/// <param name="Recommended">The value Bethini Pie recommends, if it has one.</param>
public sealed record ResolvedSetting(
	string Section,
	string Key,
	string Value,
	IniFile? Source,
	string DefaultIni = GameSettingDefaults.DefaultIni,
	string? Default = null,
	string? Recommended = null)
{
	/// <summary>The suggested value, either Bethini's recommendation or the default.</summary>
	public string? Wanted => Recommended ?? Default;

	/// <summary>Whether the default is already the wanted value, so removing the setting fixes it.</summary>
	public bool DefaultIsWanted => Default is not null && Wanted is not null && ValuesEqual(Default, Wanted);

	/// <summary>Whether the value matches <see cref="Wanted" />. True if there's nothing to compare to.</summary>
	public bool IsWanted => Wanted is null || ValuesEqual(Value, Wanted);

	/// <summary>Whether this is the default rather than a value from an INI file.</summary>
	public bool IsDefault => Source is null;

	/// <summary>The value as an integer, or null if it isn't one.</summary>
	public int? AsInt =>
		int.TryParse(Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

	/// <summary>The value as a floating-point number, or null if it isn't one.</summary>
	public double? AsDouble =>
		double.TryParse(Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

	/// <summary>The value as a bool (0/1 or true/false), or null if it isn't one.</summary>
	public bool? AsBool
	{
		get
		{
			var raw = Value.Trim();
			if (bool.TryParse(raw, out var b)) return b;
			return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d != 0 : null;
		}
	}

	private static bool ValuesEqual(string a, string b)
	{
		a = a.Trim();
		b = b.Trim();
		return double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
		       double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
			? x == y
			: a.Equals(b, StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	///     <see cref="Source" /> if an INI file sets this, else the INI file the setting belongs in.
	///     Null if that file doesn't exist.
	/// </summary>
	public IniFile? EffectiveSource(Game game) => Source ?? game.GetGameIni(DefaultIni);
}

// Final values of INI settings, after every file that can override them.
public partial class Game
{
	private List<IniFile>? _pluginInis;

	/// <summary>
	///     INIs named after enabled plugins (Plugin.ini for Plugin.esp) in plugin load order. Read on first use.
	/// </summary>
	public IReadOnlyList<IniFile> PluginInis => _pluginInis ??= ReadPluginInis();

	/// <summary>
	///     Every INI that can set a game setting, lowest priority first: Fallout4.ini, Fallout4Custom.ini,
	///     Fallout4Prefs.ini, then plugin INIs in load order. Files that don't exist are skipped.
	/// </summary>
	public IEnumerable<IniFile> SettingsLayers =>
		new[] { GetGameIni("Fallout4.ini"), GetGameIni("Fallout4Custom.ini"), GetGameIni("Fallout4Prefs.ini") }
			.OfType<IniFile>()
			.Concat(PluginInis);

	/// <summary>
	///     The final value of a setting, accounting for the game INIs and every enabled plugin's INI.
	///     To check a single file instead, use <see cref="GetGameIni" /> or <see cref="PluginInis" />.
	/// </summary>
	/// <returns>
	///     The setting from the highest-priority file that sets it, else the game's default (with a null
	///     <see cref="ResolvedSetting.Source" />). Null if neither is known.
	/// </returns>
	public ResolvedSetting? ResolveSetting(string section, string key)
	{
		var known = GameSettingDefaults.Get(Profile, section, key);

		foreach (var ini in SettingsLayers.Reverse())
			if (ini.Get(section, key) is { } value)
				return known is null
					? new ResolvedSetting(section, key, value, ini)
					: new ResolvedSetting(section, key, value, ini, known.Ini, known.Default, known.Recommended);

		return known is null
			? null
			: new ResolvedSetting(section, key, known.Default, null, known.Ini, known.Default, known.Recommended);
	}

	private List<IniFile> ReadPluginInis()
	{
		List<IniFile> result = [];
		foreach (var module in ModulesLoadOrder)
		{
			var path = Path.Combine(DataPath, Path.ChangeExtension(module, ".ini"));
			path = Manager.Resolve(path)?.SourcePath ?? path;
			if (IniFile.TryRead(path) is { } ini) result.Add(ini);
		}

		return result;
	}
}
