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
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using CollectiveModdingToolkit.Services;

namespace CollectiveModdingToolkit.Models.Games;

/// <summary>The known games and variants, loaded from JSON in <c>Assets/Games</c>.</summary>
public static class GameCatalog
{
	private const string Folder = "avares://CollectiveModdingToolkit/Assets/Games/";

	/// <summary>The variant setting that forces the game itself, with no variant.</summary>
	public const string NoVariant = "none";

	private static readonly string[] GameFiles = ["fallout4.json"];
	private static readonly string[] VariantFiles = ["variants/fallout4-london.json"];

	private static readonly Lazy<IReadOnlyList<GameDefinition>> LazyGames =
		new(static () => Load(GameFiles, AppJsonContext.Default.GameDefinition));

	private static readonly Lazy<IReadOnlyList<VariantDefinition>> LazyVariants =
		new(static () => Load(VariantFiles, AppJsonContext.Default.VariantDefinition));

	public static IReadOnlyList<GameDefinition> Games => LazyGames.Value;
	public static IReadOnlyList<VariantDefinition> Variants => LazyVariants.Value;

	public static GameDefinition Default => Games[0];

	/// <summary>Every game the user can pick.</summary>
	public static IReadOnlyList<Choice> Choices => [.. Games.Select(static g => new Choice(g.Name, g.Name))];

	/// <summary>
	///     Checks a saved game and variant. An unknown game falls back to the default, and a variant of another game
	///     is dropped so it's detected.
	/// </summary>
	public static (string Game, string? Variant) Normalize(string? game, string? variant)
	{
		var definition = Games.FirstOrDefault(g => g.Name.Equals(game, StringComparison.OrdinalIgnoreCase)) ?? Default;
		if (variant == null) return (definition.Name, null);
		if (variant.Equals(NoVariant, StringComparison.OrdinalIgnoreCase)) return (definition.Name, NoVariant);

		var matched = VariantsOf(definition)
			.FirstOrDefault(v => v.Name.Equals(variant, StringComparison.OrdinalIgnoreCase));
		return (definition.Name, matched?.Name);
	}

	/// <summary>The profile for a game or variant, matched by display name.</summary>
	public static GameProfile GetProfile(string name)
	{
		var variant = Variants.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
		if (variant != null) return new GameProfile(GetGame(variant.Parent), variant);

		var game = Games.FirstOrDefault(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ??
		           throw new ArgumentException($"Unknown game \"{name}\".", nameof(name));
		return new GameProfile(game);
	}

	/// <summary>Whether a name picks a known game or variant.</summary>
	public static bool IsKnown(string? name) =>
		name != null && Choices.Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

	public static IEnumerable<VariantDefinition> VariantsOf(GameDefinition game) =>
		Variants.Where(v => v.Parent.Equals(game.Id, StringComparison.OrdinalIgnoreCase));

	/// <summary>
	///     Resolves a chosen name to its game. A variant's name is a choice of that variant; a game's name leaves the
	///     variant to be detected.
	/// </summary>
	public static (GameDefinition Game, VariantDefinition? Variant) Resolve(string name)
	{
		var profile = GetProfile(name);
		return (profile.Definition, profile.Variant);
	}

	public static GameDefinition GetGame(string id) =>
		Games.FirstOrDefault(g => g.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ??
		throw new InvalidDataException($"Unknown game id \"{id}\".");

	private static List<T> Load<T>(string[] files, JsonTypeInfo<T> info)
	{
		List<T> result = [];
		foreach (var file in files)
		{
			using var stream = AssetFiles.Open(new Uri(Folder + file));
			result.Add(JsonSerializer.Deserialize(stream, info) ??
			           throw new InvalidDataException($"{file} is empty."));
		}

		return result;
	}

	/// <summary>One entry in a game picker: a game (variant detected) or a specific variant.</summary>
	public sealed record Choice(string Name, string Label);
}
