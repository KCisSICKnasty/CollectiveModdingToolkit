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
using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Serialization;

namespace CollectiveModdingToolkit.Services;

[TomlSerializable(typeof(TomlTable))]
internal sealed partial class TomlFileContext : TomlSerializerContext;

/// <summary>A parsed TOML file. See <see cref="ISettingsFile" /> for how it's addressed.</summary>
public sealed class TomlFile : ISettingsFile
{
	private readonly TomlTable _root;

	private TomlFile(TomlTable root, string path, IReadOnlyList<SettingsIssue>? issues = null)
	{
		_root = root;
		Path = path;
		Issues = issues ?? [];
	}

	public IReadOnlyList<SettingsIssue> Issues { get; }

	public string Path { get; }

	public bool HasSection(string section) => FindTable(section) != null;

	public bool Has(string section, string key) => FindValue(section, key, out _);

	public string? Get(string section, string key) =>
		FindValue(section, key, out var value) ? Stringify(value) : null;

	/// <summary>Reads a file.</summary>
	/// <exception cref="IOException" />
	/// <exception cref="UnauthorizedAccessException" />
	/// <exception cref="TomlException" />
	public static TomlFile Read(string path) =>
		new(TomlSerializer.Deserialize(File.ReadAllText(path, Encoding.UTF8), TomlFileContext.Default.TomlTable) ??
		    throw new TomlException("The file is empty."), path);

	/// <summary>
	///     Like <see cref="Read" />, but returns null instead of throwing if the file is missing or unreadable.
	///     TOML can't be parsed partially; invalid syntax is returned empty with the error in <see cref="Issues" />.
	/// </summary>
	public static TomlFile? TryRead(string path)
	{
		try
		{
			return File.Exists(path) ? Read(path) : null;
		}
		catch (TomlException e)
		{
			Log.Error($"Invalid TOML {path}", e);
			return new TomlFile([], path, [new SettingsIssue(path, null, null, $"Invalid syntax: {e.Message}")]);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			Log.Error($"Unable to read TOML {path}", e);
			return null;
		}
	}

	private TomlTable? FindTable(string section)
	{
		var table = _root;
		if (section.Length == 0) return table;

		foreach (var part in section.Split('.'))
		{
			if (!TryGetCI(table, part, out var next) || next is not TomlTable child) return null;

			table = child;
		}

		return table;
	}

	private bool FindValue(string section, string key, out object? value)
	{
		value = null;
		var table = FindTable(section);
		return table != null && TryGetCI(table, key, out value);
	}

	private static bool TryGetCI(TomlTable table, string key, out object? value)
	{
		if (table.TryGetValue(key, out value)) return true;

		foreach (var (k, v) in table)
			if (k.Equals(key, StringComparison.OrdinalIgnoreCase))
			{
				value = v;
				return true;
			}

		return false;
	}

	private static string? Stringify(object? value) => value switch
	{
		null => string.Empty,
		string s => s,
		bool b => b ? "true" : "false",
		IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
		TomlArray a => string.Join(",", a.Select(Stringify)),
		_ => value.ToString(),
	};
}
