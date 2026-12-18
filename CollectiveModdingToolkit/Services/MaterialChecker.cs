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
using CollectiveModdingToolkit.Materials;
using CollectiveModdingToolkit.Models;

namespace CollectiveModdingToolkit.Services;

/// <summary>Which of a texture's problems get reported on the texture itself, so materials needn't repeat them.</summary>
[Flags]
public enum TextureCoverage
{
	None = 0,

	/// <summary>Format problems that break the texture (Texture Issues).</summary>
	Errors = 1,

	/// <summary>Format suggestions (Best Practices).</summary>
	Suggestions = 2,
}

/// <summary>What the material checks need to know about the game's textures.</summary>
public interface ITextureLookup
{
	/// <summary>Whether a texture exists, loose or in a loaded archive. The path is relative to Data.</summary>
	bool Exists(string path);

	/// <summary>The texture's format. Null if it couldn't be read.</summary>
	/// <param name="path">The path relative to Data.</param>
	/// <param name="needsAlpha">
	///     Whether the caller needs to know if a BC1 texture has alpha, which means reading its pixels.
	/// </param>
	TextureFacts? GetFacts(string path, bool needsAlpha);

	/// <summary>
	///     Which texture format problems the scan reports on the texture itself. Materials leave those out, since
	///     they belong to the file however it's used, and only report what depends on the slot.
	/// </summary>
	TextureCoverage GetCoverage(string path);
}

/// <summary>One problem found with a material.</summary>
public readonly record struct MaterialIssue(
	ProblemType Type,
	Severity Severity,
	string Summary,
	string? Solution = null);

/// <summary>
///     Checks BGSM/BGEM materials: that the file is what its name says, that it's in Fallout 4's format, and that the
///     textures in its slots exist and suit them.
/// </summary>
public static class MaterialChecker
{
	/// <summary>Problems that may crash the game or break rendering.</summary>
	private const Severity Error = Severity.Medium;

	/// <summary>Problems that work but are suboptimal or confusing.</summary>
	private const Severity Warning = Severity.Low;

	private const string ReportSolution = "[accent]Report it[/accent] to the mod author.";

	/// <summary>The most a material can reasonably be. Real ones are a few hundred bytes.</summary>
	public const int MaxSize = 1 << 20;

	/// <summary>The slots worth looking for next to a diffuse texture, with the file name suffix each uses.</summary>
	private static readonly (string Suffix, string Name, TextureSlotKind[] Kinds)[] Companions =
	[
		("n", "normal", [TextureSlotKind.Normal]),
		("s", "specular", [TextureSlotKind.SmoothSpec, TextureSlotKind.Specular]),
		("g", "glow", [TextureSlotKind.Glow]),
	];

	/// <summary>Options that only do something when a texture is set in a matching slot.</summary>
	private static readonly (string OptionKey, TextureSlotKind Slot)[] OptionTextures =
	[
		("bGlowmap", TextureSlotKind.Glow),
		("bEnvironmentMapping", TextureSlotKind.Environment),
		("bGrayscaleToPaletteColor", TextureSlotKind.Greyscale),
	];

	/// <param name="relative">The material's path inside Data, e.g. "Materials\Foo\Bar.bgsm".</param>
	/// <param name="data">The whole file.</param>
	/// <param name="textures">Where to find the textures it names.</param>
	/// <param name="exists">Whether another file exists at a path relative to Data, in the same place as this one.</param>
	public static List<MaterialIssue> Check(string relative, ReadOnlySpan<byte> data, ITextureLookup textures,
		Func<string, bool>? exists = null)
	{
		List<MaterialIssue> issues = [];
		var fileName = Path.GetFileName(relative);
		var ext = Path.GetExtension(fileName).ToLowerInvariant();
		var header = MaterialLoader.Inspect(data);

		if (exists != null && header.Format != MaterialFormat.Empty && HasProperSibling(relative, exists))
		{
			var wrongContent = header.Format is MaterialFormat.Json or MaterialFormat.Unknown;
			var wrongExtension = !wrongContent && ext == ".json";
			if (wrongContent || wrongExtension)
			{
				issues.Add(new MaterialIssue(ProblemType.MaterialLeftover, Warning,
					"This file isn't a usable material, but a [accent]proper material with the same name[/accent] exists next to it. It's most likely an [warning]unused leftover[/warning] from development.",
					"[accent]Tell the mod author[/accent] they can remove it. It's harmless unless something points to this file."));
				return issues;
			}
		}

		switch (header.Format)
		{
			case MaterialFormat.Empty:
				// Reported for every kind of file by the scanner's Empty Files check.
				return issues;
			case MaterialFormat.Unknown:
				issues.Add(new MaterialIssue(ProblemType.MaterialNotMaterial, Error,
					"This file is [bad]not a material[/bad]. It doesn't have a [b]BGSM[/b]/[b]BGEM[/b] header and isn't JSON.",
					ReportSolution));
				return issues;
			case MaterialFormat.Json:
				issues.Add(JsonIssue(ext));
				break;
			default:
				CheckExtension(issues, ext, header.Kind);
				if (header.Version > MaterialFile.MaxFallout4Version)
				{
					issues.Add(WrongVersionIssue(header.Version));
					return issues;
				}

				break;
		}

		MaterialFile material;
		try
		{
			material = MaterialLoader.Parse(data, fileName);
		}
		catch (InvalidDataException e)
		{
			issues.Add(new MaterialIssue(ProblemType.InvalidMaterial, Error,
				$"This material might be corrupted. It [bad]could not be read[/bad]: {e.Message}",
				ReportSolution));
			return issues;
		}

		// A JSON material may still claim a newer game's version.
		if (!material.IsFallout4Format)
		{
			issues.Add(WrongVersionIssue(material.Version));
			return issues;
		}

		CheckBlendDecal(issues, material);
		CheckTextures(issues, material, textures);
		CheckOptionTextures(issues, material);
		return issues;
	}

	/// <summary>Reports options that are on with no texture to use, or a texture set with its option off.</summary>
	private static void CheckOptionTextures(List<MaterialIssue> issues, MaterialFile material)
	{
		var slots = material.TextureSlots.ToList();
		List<string> lines = [];
		foreach (var (key, slotKind) in OptionTextures)
		{
			var option = material.Fields.FirstOrDefault(f =>
				f.Kind == MaterialFieldKind.Bool && f.JsonKey == key && f.AppliesTo(material.Version));
			var slot = slots.FirstOrDefault(s => s.Slot == slotKind);
			if (option is null || slot.Field is null) continue;

			// Windows and eyes reflect the world instead of using an environment map texture.
			if (slotKind == TextureSlotKind.Environment &&
			    material is Bgsm { EnvironmentMappingWindow: true } or Bgsm { EnvironmentMappingEye: true })
				continue;

			var enabled = (bool)option.GetValue(material);
			var hasTexture = !string.IsNullOrWhiteSpace(slot.Path);
			switch (enabled)
			{
				case true when !hasTexture:
					lines.Add(
						$"[b]{option.Label}[/b] is [warning]enabled[/warning], but [b]{slot.Field.Label}[/b] has [bad]no texture[/bad] set.");
					break;
				case false when hasTexture:
				{
					// Ignore a disabled option where enabling it would be an error.
					if ((slotKind == TextureSlotKind.Environment && IsOptionEnabled(material, "bGlowmap")) ||
					    (slotKind == TextureSlotKind.Glow && IsOptionEnabled(material, "bEnvironmentMapping")))
						continue;

					lines.Add(
						$"[b]{slot.Field.Label}[/b] has a texture set ([i]{slot.Path.Trim()}[/i]), but [b]{option.Label}[/b] is [warning]disabled[/warning], so it [bad]isn't used[/bad].");
					break;
				}
			}
		}

		if (lines.Count > 0)
			issues.Add(new MaterialIssue(ProblemType.MaterialOptionMismatch, Warning, string.Join('\n', lines),
				"[accent]Tell the mod author[/accent], or fix it in the Materials tab by either setting the texture or toggling the option."));

		// Glow maps need Environment Mapping off, and cubemaps need it on.
		if (IsOptionEnabled(material, "bGlowmap") && IsOptionEnabled(material, "bEnvironmentMapping"))
			issues.Add(new MaterialIssue(ProblemType.MaterialOptionConflict, Error,
				"[b]Glowmap[/b] and [b]Environment Mapping[/b] are both [bad]enabled[/bad]. Glow maps need Environment Mapping [accent]off[/accent].",
				"[accent]Report it[/accent] to the mod author, or open it in the Materials tab and [accent]disable Environment Mapping[/accent] (or Glowmap)."));
	}

	private static bool IsOptionEnabled(MaterialFile material, string key) =>
		material.Fields.FirstOrDefault(f =>
			f.Kind == MaterialFieldKind.Bool && f.JsonKey == key && f.AppliesTo(material.Version)) is { } field &&
		(bool)field.GetValue(material);

	private static void CheckBlendDecal(List<MaterialIssue> issues, MaterialFile material)
	{
		if (material is not { Kind: MaterialKind.Bgsm, Decal: false }) return;

		var blends = material.AlphaBlendMode switch
		{
			AlphaBlendMode.None or AlphaBlendMode.Unknown => false,
			AlphaBlendMode.Custom => material.CustomAlphaBlend.A != 0,
			_ => true,
		};
		if (!blends) return;

		issues.Add(new MaterialIssue(ProblemType.MaterialBlendNoDecal, Error,
			$"This material uses [accent]alpha blending[/accent] ([b]{material.AlphaBlendMode}[/b]) but [bad]Decal isn't checked[/bad]. The mesh will be [bad]invisible[/bad] in-game.",
			"[accent]Report it[/accent] to the mod author, or open it in the Materials tab and [accent]enable Decal[/accent] (or set Alpha Blend Mode to None)."));
	}

	private static bool HasProperSibling(string relative, Func<string, bool> exists)
	{
		var stem = Path.ChangeExtension(relative, null);
		return (exists(stem + ".bgsm") && !relative.EndsWith(".bgsm", StringComparison.OrdinalIgnoreCase))
		       || (exists(stem + ".bgem") && !relative.EndsWith(".bgem", StringComparison.OrdinalIgnoreCase));
	}

	// Tested in-game; whatever the extension (.bgsm or .json), JSON text makes the mesh invisible or crashes the game.
	private static MaterialIssue JsonIssue(string ext) =>
		new(ProblemType.MaterialJson, Error,
			$"This [b]{ext}[/b] file contains [accent]JSON text[/accent] instead of the binary material format. Fallout 4 [bad]can't load it[/bad]. The mesh will be invisible or the game may crash.",
			"[accent]Open it in the Materials tab and save it[/accent] to convert it to a binary material. The file extension doesn't matter; the game reads the material from its contents, not its name.");

	// Tested in-game; version 3 makes the mesh invisible, and versions 10 and 20 crash the game.
	private static MaterialIssue WrongVersionIssue(uint? version) =>
		new(ProblemType.MaterialWrongVersion, Error,
			$"This material is [bad]version {version}[/bad], which is for [accent]Fallout 76 (or a newer game)[/accent]. Fallout 4 only supports versions up to [accent]{MaterialFile.MaxFallout4Version}[/accent], and will show an invisible mesh or crash.",
			"[accent]Convert it[/accent] to Fallout 4's format in the Materials tab, or [accent]report it[/accent] to the mod author.");

	private static void CheckExtension(List<MaterialIssue> issues, string ext, MaterialKind? kind)
	{
		var actual = kind == MaterialKind.Bgem ? "BGEM (effect material)" : "BGSM (shader material)";
		var correct = kind == MaterialKind.Bgem ? ".bgem" : ".bgsm";
		switch (ext)
		{
			case ".bgsm" when kind != MaterialKind.Bgsm:
			case ".bgem" when kind != MaterialKind.Bgem:
				issues.Add(new MaterialIssue(ProblemType.MaterialWrongExtension, Error,
					$"This file has a [bad]{ext}[/bad] extension but contains a [accent]{actual}[/accent]. The game picks how to read a material from its extension, so the mesh will be invisible or render incorrectly.",
					$"[accent]Rename[/accent] it to [b]{correct}[/b] and make sure whatever uses it points to the new name."));
				break;
			case ".json":
				// Tested in-game; a BGSM named .json works. A .bgem name makes the game read a BGSM as an effect material,
				// so the game seems to treat everything that isn't .bgem as a BGSM. A BGEM named .json is untested but
				// would be read the wrong way round.
				issues.Add(kind == MaterialKind.Bgsm
					? new MaterialIssue(ProblemType.MaterialWrongExtension, Warning,
						$"This file is named [warning].json[/warning] but contains a binary [accent]{actual}[/accent]. The game reads it anyway, but it's the wrong name.",
						$"[accent]Rename[/accent] it to [b]{correct}[/b] and make sure whatever uses it points to the new name.")
					: new MaterialIssue(ProblemType.MaterialWrongExtension, Error,
						$"This file is named [bad].json[/bad] but contains a binary [accent]{actual}[/accent], which the game won't read correctly under that name.",
						$"[accent]Rename[/accent] it to [b]{correct}[/b] and make sure whatever uses it points to the new name."));
				break;
		}
	}

	private static void CheckTextures(List<MaterialIssue> issues, MaterialFile material, ITextureLookup textures)
	{
		List<(Severity Severity, ProblemType Type, string Line)> lines = [];
		foreach (var (field, slot, raw) in material.TextureSlots)
		{
			if (string.IsNullOrWhiteSpace(raw)) continue;

			var label = $"[b]{field.Label}[/b] ([i]{raw.Trim()}[/i])";
			var path = NormalizeTexturePath(raw);
			if (!path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
			{
				if (string.IsNullOrEmpty(Path.GetExtension(path)))
				{
					// Tested in-game; the texture isn't found even when the .dds exists.
					var withExtension = path + ".dds";
					var found = textures.Exists(withExtension);
					lines.Add((Error, ProblemType.MaterialTextureExtension, found
						? $"{label}: [bad]is missing its .dds extension[/bad]. The game won't find it, though [accent]{withExtension[9..]}[/accent] exists."
						: $"{label}: [bad]is missing its .dds extension[/bad], so the game won't find it. No matching .dds file was found either."));
					continue;
				}

				// Always an error as it's the wrong file type. Tested in-game; a .tga crashes, a .png loads with wrong colors.
				lines.Add((Error, ProblemType.MaterialTextureNotDds,
					$"{label}: [bad]isn't a DDS file[/bad]. The game can only load .dds textures, and may crash or show the wrong colors."));
				continue;
			}

			var exists = textures.Exists(path);
			if (!exists)
				// Always an error even where the game copes (a missing normal just looks flat, a missing diffuse is
				// magenta), a missing file means the author forgot it or used the wrong path.
				lines.Add((Error, ProblemType.MaterialMissingTexture,
					$"{label}: [bad]texture not found[/bad] in Data, your mods, or any loaded archive."));

			// Tested in-game; wrong formats, slots, and cubemaps look odd but never crash or go invisible.
			var facts = exists
				? textures.GetFacts(path,
					TextureSlotRules.AlphaMatters(slot, path, material.UsesAlpha) ||
					TextureSlotRules.AlphaMattersByName(path))
				: null;
			var coverage = exists ? textures.GetCoverage(path) : TextureCoverage.None;
			var byName = facts is { } known ? TextureSlotRules.EvaluateByName(path, known) : [];
			foreach (var problem in TextureSlotRules.Evaluate(slot, path, facts, material.UsesAlpha))
			{
				var type = SlotProblemType(problem);

				// Ignore missing alpha for BGEM. Reportedly, many use methods that do not require an alpha channel to function.
				// TODO: Investigate a more nuanced check for BGEM requiring an alpha channel
				if (type == ProblemType.MaterialMissingAlpha && material.Kind == MaterialKind.Bgem) continue;

				if (!IsReportedOnTexture(problem, byName, coverage) &&
				    !Scanner.IsWhitelisted(type, Path.GetFileName(path), path))
					lines.Add((Warning, type, $"{label}: {Describe(problem, slot)}"));
			}
		}

		CheckUnusedCompanions(lines, material, textures);

		// One result per kind of problem, so a material with several shows up under each.
		foreach (var group in lines.GroupBy(static l => l.Type))
			issues.Add(new MaterialIssue(group.Key, group.First().Severity,
				string.Join('\n', group.Select(static l => l.Line)), TextureSolution(group.Key)));
	}

	/// <summary>
	///     Where the diffuse has a normal, specular, or glow texture beside it that the material doesn't use, suggests
	///     assigning it. Textures are found by swapping the diffuse's suffix (or adding one if it has none).
	/// </summary>
	private static void CheckUnusedCompanions(List<(Severity Severity, ProblemType Type, string Line)> lines,
		MaterialFile material, ITextureLookup textures)
	{
		var slots = material.TextureSlots.ToList();
		var diffuse =
			slots.FirstOrDefault(s => s.Slot == TextureSlotKind.Diffuse && !string.IsNullOrWhiteSpace(s.Path));
		if (diffuse.Path is null) return;

		var path = NormalizeTexturePath(diffuse.Path);
		if (!path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) return;

		var stem = path[..^4];
		if (stem.EndsWith("_d", StringComparison.OrdinalIgnoreCase)) stem = stem[..^2];

		foreach (var (suffix, name, kinds) in Companions)
		{
			// Skip slots this version of material doesn't have, or that are already set.
			var applicable = slots.Where(s => kinds.Contains(s.Slot)).ToList();
			if (applicable.Count == 0 || applicable.Any(s => !string.IsNullOrWhiteSpace(s.Path))) continue;

			var candidate = $"{stem}_{suffix}.dds";
			if (!textures.Exists(candidate)) continue;

			lines.Add((Warning, ProblemType.MaterialUnusedTexture,
				$"[b]{applicable[0].Field.Label}[/b] is [warning]empty[/warning], but a matching {name} texture exists: [accent]{candidate[9..]}[/accent]."));
		}
	}

	/// <summary>
	///     Whether the texture's check already reported this problem.
	/// </summary>
	private static bool IsReportedOnTexture(TextureProblem problem, List<TextureProblem> byName,
		TextureCoverage coverage)
	{
		if (!TextureSlotRules.IsFormatProblem(problem.Kind) || !byName.Contains(problem)) return false;

		return coverage.HasFlag(problem.Kind == TextureProblemKind.WrongFormat
			? TextureCoverage.Errors
			: TextureCoverage.Suggestions);
	}

	private static ProblemType SlotProblemType(TextureProblem problem) => problem.Kind switch
	{
		TextureProblemKind.NotCubemap or TextureProblemKind.UnexpectedCubemap => ProblemType.MaterialCubemap,
		TextureProblemKind.WrongFormat when problem.Detail is "BC4" or "BC5" or "single-channel" =>
			ProblemType.MaterialMissingChannel,
		TextureProblemKind.WrongFormat => ProblemType.MaterialWrongFormat,
		TextureProblemKind.UnneededAlpha => ProblemType.MaterialUnneededAlpha,
		TextureProblemKind.MissingAlpha => ProblemType.MaterialMissingAlpha,
		TextureProblemKind.SuffixMismatch => ProblemType.MaterialSlotMismatch,
		_ => ProblemType.MaterialNonStandardFormat,
	};

	private static string TextureSolution(ProblemType type) => type switch
	{
		ProblemType.MaterialMissingTexture =>
			"[accent]Report it[/accent] to the mod author. Check that the texture exists and the path is correct.",
		ProblemType.MaterialTextureExtension =>
			"[accent]Report it[/accent] to the mod author. The material needs to reference the texture [accent]with its .dds extension[/accent].",
		ProblemType.MaterialTextureNotDds =>
			"[accent]Report it[/accent] to the mod author. The texture needs to be converted to [accent]DDS[/accent].",
		ProblemType.MaterialUnusedTexture =>
			"[accent]Tell the mod author[/accent], or set the texture in the Materials tab, if the file is meant for this material.",
		_ =>
			"These work in-game, but [accent]tell the mod author[/accent] if you think the texture is in the wrong slot or the wrong format.",
	};

	private static string Describe(TextureProblem problem, TextureSlotKind slot) =>
		problem.Kind switch
		{
			TextureProblemKind.NotCubemap =>
				"an environment map must be a [accent]cubemap[/accent], but this [bad]isn't one[/bad].",
			TextureProblemKind.UnexpectedCubemap =>
				"this slot isn't for environment maps, but the texture [bad]is a cubemap[/bad].",
			TextureProblemKind.WrongFormat =>
				$"the texture is [bad]{problem.Detail}[/bad], which {TextureChecker.WrongFormatReason(problem.Detail)}.",
			TextureProblemKind.NonStandardFormat or TextureProblemKind.UnneededAlpha =>
				$"the texture is [warning]{problem.Detail}[/warning], which {TextureChecker.FormatDrawback(problem.Detail)}. Vanilla files use [accent]BC5[/accent] for this slot.{TextureChecker.AlphaCaveat(problem.Kind, slot)}",
			TextureProblemKind.MissingAlpha =>
				$"the material uses alpha, but the texture is [warning]{problem.Detail}[/warning] and has [warning]no alpha channel[/warning].",
			TextureProblemKind.SuffixMismatch =>
				$"the file name says it's a [warning]{problem.Detail}[/warning], which is a different kind of texture.",
			_ => "unknown problem.",
		};

	/// <summary>
	///     Turns a texture path from a material into a Data-relative path with backslashes. Fallout 4's materials leave
	///     out the leading "Textures\", and some tools add "Data\".
	/// </summary>
	private static string NormalizeTexturePath(string raw)
	{
		var path = raw.Trim().Replace('/', '\\').TrimStart('\\');
		if (path.StartsWith(@"data\", StringComparison.OrdinalIgnoreCase)) path = path[5..];

		return path.StartsWith(@"textures\", StringComparison.OrdinalIgnoreCase) ? path : @"textures\" + path;
	}
}
