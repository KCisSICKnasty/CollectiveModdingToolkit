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
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using CollectiveModdingToolkit.Controls;
using CollectiveModdingToolkit.Models;

namespace CollectiveModdingToolkit.Services;

/// <summary>
///     Builds a single self-contained HTML page that mirrors the Scanner tab.
/// </summary>
public static class HtmlReport
{
	/// <summary>CSS variable name and the app resource it is read from. A missing resource keeps the fallback.</summary>
	private static readonly (string Var, string Key, string Fallback)[] Brushes =
	[
		("bg", "BgBrush", "#1C1C1C"),
		("bg-raised", "BgRaisedBrush", "#2B2B2B"),
		("bg-sunken", "BgSunkenBrush", "#0D0D0D"),
		("highlight", "HighlightBrush", "rgba(255,255,255,.09)"),
		("stroke", "StrokeMidBrush", "#808080"),
		("stroke-subtle", "StrokeSubtleBrush", "#3A3A3A"),
		("text", "TextBrush", "#C0C0C0"),
		("text-bright", "TextBrushBright", "#B2B2B2"),
		("neutral", "NeutralBrush", "#808080"),
		("neutral2", "Neutral2Brush", "#FFE4C4"),
		("good", "GoodBrush", "#32CD32"),
		("caution", "CautionBrush", "#DAA520"),
		("warning", "WarningBrush", "#FFA500"),
		("bad", "BadBrush", "#FF6347"),
		("blue", "BlueBrush", "#5F9EA0"),
		("purple", "PurpleBrush", "#9370DB"),
		("accent", "AccentBrightBrush", "#57FF64"),
		("accent-base", "AccentBrush", "#05B62E"),
		("accent-tint", "AccentTintBrush", "rgba(5,182,46,.2)"),
		("on-accent", "OnAccentBrush", "#0D0D0D"),
	];

	private static readonly (string Var, string Key, double Fallback)[] Sizes =
	[
		("size-base", "FontSizeBase", 16),
		("size-small", "Small", 14),
		("size-smaller", "Smaller", 12),
	];

	public static string Build(IReadOnlyList<ProblemInfo> problems, Func<ProblemInfo, string> modName,
		string gameName)
	{
		var html = new StringBuilder(Template());
		var versionString =
			Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ?? "0.0";
		html.Replace("<!--{{TITLE}}-->",
			WebUtility.HtmlEncode($"CM Toolkit v{versionString} - {gameName} Scan Results"));
		html.Replace("/*{{VARS}}*/", ThemeVariables());
		html.Replace("'{{DATA}}'", ProblemsJson(problems, modName));
		return html.ToString();
	}

	private static string ThemeVariables()
	{
		var css = new StringBuilder();
		css.Append(":root {");
		foreach (var (name, key, fallback) in Brushes)
			css.Append("--").Append(name).Append(':').Append(Lookup(key) is { } c ? ToCss(c) : fallback).Append(';');

		foreach (var (name, key, fallback) in Sizes)
			css.Append("--").Append(name).Append(':')
				.Append((Lookup(key) is double d ? d : fallback).ToString(CultureInfo.InvariantCulture)).Append("px;");

		css.Append("--font:").Append(FontStack()).Append(';');
		css.Append("--mono:").Append(FontStack("MonoFont", "'Fira Mono', Consolas, monospace")).Append(';');
		css.Append('}');
		return css.ToString();
	}

	/// <summary>Resolves a theme resource for the current theme variant. Brushes come back as colors.</summary>
	private static object? Lookup(string key)
	{
		if (Application.Current is not { } app ||
		    !app.TryGetResource(key, app.ActualThemeVariant, out var value)) return null;

		return value switch
		{
			ISolidColorBrush brush => brush.Color,
			_ => value,
		};
	}

	private static string FontStack(string key = "Readable", string fallback = "'Segoe UI', system-ui, sans-serif") =>
		// Embedded fonts are named "avares://.../Fonts#Fira Sans"; the part after '#' is the installed-font name.
		Lookup(key) is FontFamily { Name: { Length: > 0 } name }
			? $"'{name.Replace("'", "")}', {fallback}"
			: fallback;

	private static string ToCss(object value) =>
		value is Color c
			? c.A == 255
				? $"#{c.R:X2}{c.G:X2}{c.B:X2}"
				: $"rgba({c.R},{c.G},{c.B},{(c.A / 255.0).ToString("0.###", CultureInfo.InvariantCulture)})"
			: string.Empty;

	private static string ProblemsJson(IReadOnlyList<ProblemInfo> problems, Func<ProblemInfo, string> modName)
	{
		using MemoryStream stream = new();
		using (Utf8JsonWriter json = new(stream))
		{
			json.WriteStartArray();
			foreach (var p in problems)
			{
				json.WriteStartObject();
				json.WriteString("title", p.ListTitle ?? p.DisplayName);
				json.WriteString("file", p.DisplayName);
				json.WriteString("problem", p.Problem);
				json.WriteString("mod", modName(p));
				json.WriteBoolean("hasMod", p.Mod != null);
				json.WriteString("level", (p.IsInfo ? StatusLevel.None : p.Level).ToString());
				json.WriteString("location", p.HasPath ? p.RelativePath : null);
				json.WriteString("summary", RichText.ToHtml(p.Summary));
				json.WriteString("solution", p.Solution is null ? null : RichText.ToHtml(p.Solution));
				json.WriteString("url", IsWebUrl(p.Url) ? p.Url : null);
				json.WriteString("plain", Plain(p, modName(p)));
				if (p.ItemList is { } items)
				{
					json.WriteString("itemsLabel", p.ItemListLabel);
					json.WriteString("itemsTitle", p.ItemListTitle);
					json.WriteStartArray("items");
					foreach (var item in items) json.WriteStringValue(item);
					json.WriteEndArray();
				}

				json.WriteEndObject();
			}

			json.WriteEndArray();
		}

		// Utf8JsonWriter's default encoder already escapes <, >, and &, so this can't close the script tag.
		return Encoding.UTF8.GetString(stream.ToArray());
	}

	/// <summary>Only http(s) links are clickable in the page; anything else would be a script-injection route.</summary>
	private static bool IsWebUrl(string? url) =>
		Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

	/// <summary>The same text as the Scanner's Copy Details button.</summary>
	private static string Plain(ProblemInfo p, string mod)
	{
		StringBuilder text = new();
		text.AppendLine($"File: {p.DisplayName}");
		text.AppendLine($"Mod: {mod}");
		if (p.HasPath) text.AppendLine($"Location: {p.RelativePath}");

		text.AppendLine($"Summary: {RichText.Strip(p.Summary)}");
		text.AppendLine($"Solution: {(p.Solution is null ? "No solution suggestion." : RichText.Strip(p.Solution))}");
		return text.ToString();
	}

	private static string Template()
	{
		using var stream = AssetLoader.Open(new Uri("avares://CollectiveModdingToolkit/Assets/report.html"));
		using StreamReader reader = new(stream, Encoding.UTF8);
		return reader.ReadToEnd();
	}
}
