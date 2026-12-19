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

using System.Collections.Generic;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace CollectiveModdingToolkit.Views;

/// <summary>A scrollable list of lines, for problems that are about many files at once.</summary>
public partial class ListWindow : Window
{
	// ReSharper disable once MemberCanBePrivate.Global
	public ListWindow()
	{
		InitializeComponent();

		if (Design.IsDesignMode)
		{
			Title = "Junk Files";
			InfoText.Text = "These files are not needed and can be removed.";
			InfoText.IsVisible = true;
			ItemList.ItemsSource = new[]
			{
				@"Data\Textures\Example\ExampleTexture_d.dds",
				@"Data\Textures\Example\ExampleTexture_n.dds",
				@"Data\Meshes\Example\ExampleMesh.nif",
				@"Data\SKSE\Plugins\ExamplePlugin\config.json",
				@"Data\ExampleMod - Main.ba2",
				@"Data\ExampleMod.esp",
			};
			return;
		}

		KeyDown += (_, e) =>
		{
			if (e.Key == Key.Escape) Close();
		};
	}

	public static void Open(Window? owner, string title, IReadOnlyList<string> lines, string? info)
	{
		ListWindow window = new()
		{
			Title = title,
			InfoText = { Text = info, IsVisible = info is { Length: > 0 } },
			ItemList = { ItemsSource = lines },
		};
		if (owner != null)
			window.ShowDialog(owner);
		else
			window.Show();
	}

	// A form ID reference like "[STAT:010007FF]": a record signature and 6-8 hex digits.
	[GeneratedRegex(@"\[[A-Za-z_]{4}:(?<id>[0-9A-Fa-f]{6,8})\]")]
	private static partial Regex FormIdRegex();

	private async void Button_Click_Copy(object? sender, RoutedEventArgs e)
	{
		try
		{
			if (sender is not Button { DataContext: string text }) return;
			if (FormIdRegex().Match(text) is { Success: true } match) text = match.Groups["id"].Value;
			if (Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
		}
		catch
		{
			// ignored
		}
	}

	private void Button_Click_Close(object? sender, RoutedEventArgs e) => Close();
}
