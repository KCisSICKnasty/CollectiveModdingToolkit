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
using System.Text;

namespace CollectiveModdingToolkit.Services;

/// <summary>
///     A parsed INI file. Section and key names are case-insensitive.
///     Several files can be layered, later ones overriding earlier ones.
/// </summary>
public sealed class IniFile : ISettingsFile
{
	private static readonly string[] GameInis = ["Fallout4.ini", "Fallout4Custom.ini", "Fallout4Prefs.ini"];

	private readonly List<SettingsIssue> _issues;

	private readonly Dictionary<string, Dictionary<string, (string Key, string Value)>> _sections =
		new(StringComparer.OrdinalIgnoreCase);

	private IniFile(string path, List<SettingsIssue> issues, IReadOnlyList<IniFile>? layers = null)
	{
		Path = path;
		_issues = issues;
		Layers = layers ?? [this];
	}

	/// <summary>
	///     The individual files this was built from, in override order.
	///     A single file is its own only layer.
	/// </summary>
	public IReadOnlyList<IniFile> Layers { get; }

	/// <summary>The names of the sections in the file.</summary>
	public IEnumerable<string> Sections => _sections.Keys;

	public IReadOnlyList<SettingsIssue> Issues => _issues;

	/// <summary>The file this was read from. For layered files, the first one.</summary>
	public string Path { get; }

	public bool HasSection(string section) => _sections.ContainsKey(section);

	/// <summary>Whether the key exists, even if its value is empty.</summary>
	public bool Has(string section, string key) =>
		_sections.TryGetValue(section, out var keys) && keys.ContainsKey(key);

	/// <returns>The raw value, or null if the section or key is missing.</returns>
	public string? Get(string section, string key) =>
		_sections.TryGetValue(section, out var keys) && keys.TryGetValue(key, out var entry) ? entry.Value : null;

	public bool TryGetInt(string section, string key, out int value)
	{
		value = 0;
		return Get(section, key) is { } raw &&
		       int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
	}

	public bool TryGetDouble(string section, string key, out double value)
	{
		value = 0;
		return Get(section, key) is { } raw &&
		       double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
	}

	/// <summary>Reads 0/1 and true/false, case-insensitive.</summary>
	public bool? GetBool(string section, string key)
	{
		var raw = Get(section, key)?.Trim();
		if (raw == null) return null;
		if (bool.TryParse(raw, out var b)) return b;
		return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d != 0 : null;
	}

	/// <returns>The layer read from the file with this name (case-insensitive), or null.</returns>
	public IniFile? GetLayer(string fileName) =>
		Layers.FirstOrDefault(l =>
			System.IO.Path.GetFileName(l.Path).Equals(fileName, StringComparison.OrdinalIgnoreCase));

	/// <summary>Parses INI text that didn't come from a file. <paramref name="path" /> only labels it.</summary>
	public static IniFile FromText(string path, string text)
	{
		var issues = new List<SettingsIssue>();
		var file = new IniFile(path, issues);
		file.Parse([.. text.Split('\n').Select(static l => l.TrimEnd('\r'))], issues);
		return file;
	}

	/// <summary>Reads a single file. Invalid lines are skipped and reported in <see cref="Issues" />.</summary>
	/// <exception cref="IOException" />
	/// <exception cref="UnauthorizedAccessException" />
	public static IniFile Read(string path)
	{
		var issues = new List<SettingsIssue>();
		var file = new IniFile(path, issues);
		var bytes = File.ReadAllBytes(path);
		var isGameIni = System.IO.Path.GetFileName(path) is { } name &&
		                GameInis.Contains(name, StringComparer.OrdinalIgnoreCase);
		var (encoding, bomLength) = DetectEncoding(bytes);
		if (isGameIni)
		{
			// The game's own Fallout4Prefs.ini and Fallout4_Default.ini are plain ASCII/UTF-8 with no BOM.
			var problem = bomLength > 0
				? $"File is saved as {encoding.EncodingName} with a byte order mark (BOM). Save it as UTF-8 without BOM or the first section will be skipped by the game."
				: !IsValidUtf8(bytes)
					? "File is not valid UTF-8. Save it as UTF-8 without BOM or the game may fail to read it."
					: null;
			if (problem != null) issues.Add(new SettingsIssue(path, 1, null, problem));
		}

		var text = encoding.GetString(bytes, bomLength, bytes.Length - bomLength);
		file.Parse([.. text.Split('\n').Select(static l => l.TrimEnd('\r'))], issues);
		return file;
	}

	private static (Encoding Encoding, int BomLength) DetectEncoding(byte[] b) => b switch
	{
		[0xFF, 0xFE, 0, 0, ..] => (new UTF32Encoding(false, false), 4),
		[0, 0, 0xFE, 0xFF, ..] => (new UTF32Encoding(true, false), 4),
		[0xEF, 0xBB, 0xBF, ..] => (Encoding.UTF8, 3),
		[0xFF, 0xFE, ..] => (Encoding.Unicode, 2),
		[0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2),
		_ => (Encoding.UTF8, 0),
	};

	private static bool IsValidUtf8(byte[] bytes)
	{
		try
		{
			_ = new UTF8Encoding(false, true).GetString(bytes);
			return true;
		}
		catch (DecoderFallbackException)
		{
			return false;
		}
	}

	/// <summary>
	///     Reads files in order, each overriding the ones before it (like Fallout4.ini then Fallout4Custom.ini).
	///     Files that don't exist are skipped.
	/// </summary>
	/// <returns>Null if none of the files exist.</returns>
	/// <exception cref="IOException" />
	/// <exception cref="UnauthorizedAccessException" />
	public static IniFile? ReadLayered(params string[] paths)
	{
		List<IniFile> layers = [];
		foreach (var path in paths)
			if (File.Exists(path))
				layers.Add(Read(path));

		if (layers.Count == 0) return null;
		if (layers.Count == 1) return layers[0];

		var merged = new IniFile(layers[0].Path, [.. layers.SelectMany(static l => l._issues)], layers);
		foreach (var layer in layers)
		foreach (var (section, keys) in layer._sections)
		{
			if (!merged._sections.TryGetValue(section, out var target))
				merged._sections[section] =
					target = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

			foreach (var (name, entry) in keys) target[name] = entry;
		}

		return merged;
	}

	/// <summary>Like <see cref="Read" />, but returns null instead of throwing if the file is missing or unreadable.</summary>
	public static IniFile? TryRead(string path)
	{
		try
		{
			return File.Exists(path) ? Read(path) : null;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			Log.Error($"Unable to read INI {path}", e);
			return null;
		}
	}

	/// <summary>
	///     Lenient line-by-line parse. Syntax errors are reported and skipped. Duplicate keys are reported and the last value
	///     is kept.
	/// </summary>
	private void Parse(string[] lines, List<SettingsIssue> issues)
	{
		Dictionary<string, (string Key, string Value)>? current = null;
		var currentName = string.Empty;
		Dictionary<string, int> firstSeen = new(StringComparer.OrdinalIgnoreCase);

		for (var i = 0; i < lines.Length; i++)
		{
			var raw = lines[i];
			var number = i + 1;

			var line = raw.Trim();
			if (line.Length == 0 || line[0] is ';' or '#') continue;

			var invisible = FindInvisible(raw);
			if (invisible.Count > 0)
			{
				var names = string.Join(", ", invisible.Select(static c => $"U+{(int)c:X4}").Distinct());
				issues.Add(new SettingsIssue(Path, number, MakeVisible(raw),
					$"Contains [bad]invisible characters ({names})[/bad]. The game skips or crashes on lines like this."));
				continue;
			}

			if (line[0] == '[')
			{
				var close = line.IndexOf(']');
				if (close < 0 || (line[(close + 1)..].Trim() is { Length: > 0 } rest && rest[0] is not (';' or '#')))
				{
					issues.Add(new SettingsIssue(Path, number, raw, "[bad]Invalid section header[/bad]."));
					continue;
				}

				var name = line[1..close].Trim();
				currentName = name;
				if (!_sections.TryGetValue(name, out current))
					_sections[name] =
						current = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

				continue;
			}

			var eq = line.IndexOf('=');
			if (eq <= 0)
			{
				issues.Add(new SettingsIssue(Path, number, raw,
					eq == 0
						? "[bad]Setting has no name[/bad]."
						: "[bad]Not a section, setting, or comment[/bad]. Settings need an '='."));
				continue;
			}

			if (current == null)
			{
				issues.Add(new SettingsIssue(Path, number, raw, "Setting is [bad]before any [Section][/bad]."));
				continue;
			}

			var key = line[..eq].Trim();
			if (!firstSeen.TryAdd($"{currentName}\0{key}", number))
				issues.Add(new SettingsIssue(Path, number, raw,
					$"[warning]Duplicate setting[/warning] (first on line {firstSeen[$"{currentName}\0{key}"]}). [accent]Remove the extra lines[/accent] so it's clear which value applies."));

			current[key] = (key, line[(eq + 1)..].Trim());
		}
	}

	/// <summary>Control (except tab) and format characters, such as zero-width space or byte order mark.</summary>
	private static List<char> FindInvisible(string line)
	{
		List<char> found = [];
		foreach (var c in line)
			if (c != '\t' && CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Control
				    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
				found.Add(c);

		return found;
	}

	/// <summary>Replaces invisible characters with a visible <c>&lt;U+XXXX&gt;</c> marker.</summary>
	private static string MakeVisible(string line)
	{
		StringBuilder sb = new();
		foreach (var c in line)
			if (c != '\t' && CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Control
				    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
				sb.Append($"<U+{(int)c:X4}>");
			else
				sb.Append(c);

		return sb.ToString();
	}

	/// <returns>The names of the keys in the section, empty if it's missing.</returns>
	public IEnumerable<string> Keys(string section)
	{
		if (!_sections.TryGetValue(section, out var keys)) yield break;

		foreach (var entry in keys.Values) yield return entry.Key;
	}
}
