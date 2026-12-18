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
using System.Collections.ObjectModel;
using System.IO;
using CollectiveModdingToolkit.Controls;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CollectiveModdingToolkit.Models;

public enum PathType
{
	File,
	Directory,
}

public enum Severity
{
	Unknown,
	NoImpact,
	Low,
	Medium,
	Critical,
}

public enum ProblemType
{
	Unknown,
	JunkFile,
	UnexpectedFormat,
	LoosePrevis,
	AnimTextDataFolder,
	InvalidArchive,
	InvalidModule,
	InvalidArchiveName,
	F4SEOverride,
	FileNotFound,
	WrongVersion,
	LimitExceeded,
	NoModManager,
	UnknownGameVersion,
	RaceSubgraphs,
	InvalidTexture,
	EmptyFile,
	InvalidMaterial,
	MaterialNotMaterial,
	MaterialJson,
	MaterialWrongVersion,
	MaterialWrongExtension,
	MaterialLeftover,
	MaterialMissingTexture,
	MaterialTextureExtension,
	MaterialTextureNotDds,
	MaterialCubemap,
	MaterialWrongFormat,
	MaterialMissingChannel,
	MaterialNonStandardFormat,
	MaterialUnneededAlpha,
	MaterialMissingAlpha,
	MaterialSlotMismatch,
	MaterialBlendNoDecal,
	MaterialUnusedTexture,
	MaterialOptionMismatch,
	MaterialOptionConflict,
	Configuration,
	ScanError,
	TextureCubemap,
	TextureDimensions,
	TextureMipmaps,
	TextureWrongFormat,
	TextureMissingChannel,
	TextureNonStandardFormat,
	TextureUnneededAlpha,
	TextureSwappedChannels,
	TextureIncompleteData,
	TextureExtraData,
	TextureName,
	FileCopy,
	IncompatibleMod,
	BadModFile,
	ModuleMissingMaster,
	ModuleInvalidWorkshopObject,
}

/// <summary>What kind of fix a problem suggests. The text itself is in <see cref="ProblemInfo.Solution" />.</summary>
public enum SolutionType
{
	None,
	ArchiveFolder,
	DeleteOrIgnoreFile,
	DeleteOrIgnoreFolder,
	ConvertDeleteOrIgnoreFile,
	RenameArchive,
	DownloadMod,
	VerifyFiles,
	UnknownFormat,
	RemoveMod,
	RemoveModOrDowngrade,
	FixHighDpi,
	FixCubemapHeader,
	FixCubemapFlag,
}

/// <summary>
///     One thing worth the user's attention: a bad file, a count over a game limit, a missing requirement.
///     Found by the Overview checks and (later) the Scanner, and shown with the same UI.
/// </summary>
public class ProblemInfo : ObservableObject
{
	public ProblemInfo(
		ProblemType type,
		Severity severity,
		string summary,
		string? fullPath = null,
		string? basePath = null,
		string? mod = null,
		string? solution = null,
		SolutionType solutionType = SolutionType.None,
		string? url = null,
		Collection<string>? itemList = null)
	{
		Type = type;
		Problem = Describe(type);
		Severity = severity;
		Summary = summary;
		Mod = mod;
		Solution = solution;
		SolutionType = solutionType;
		Url = url;
		ItemList = itemList;

		if (string.IsNullOrEmpty(fullPath)) return;

		FullPath = fullPath;
		BasePath = basePath ?? string.Empty;
		FileName = Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
		RelativePath = string.IsNullOrEmpty(basePath) ? FileName : MakeRelative(basePath, fullPath);
		PathType = Directory.Exists(fullPath) ? PathType.Directory : PathType.File;
	}

	/// <summary>Creates a problem from just a file's details. Used by the scanner's sample data.</summary>
	public ProblemInfo(string fileName, string fullPath, string basePath, PathType pathType, string problem,
		Severity severity, string? mod = null, string? solution = null, Collection<string>? itemList = null)
	{
		Type = ProblemType.Unknown;
		FileName = fileName;
		FullPath = fullPath;
		BasePath = basePath;
		RelativePath = MakeRelative(basePath, fullPath);
		PathType = pathType;
		Problem = problem;
		Summary = problem;
		Severity = severity;
		Mod = mod;
		Solution = solution;
		ItemList = itemList;
	}

	public ProblemType Type { get; }

	/// <summary>Short name of the kind of problem, e.g. "File Not Found".</summary>
	public string Problem { get; }

	/// <summary><see cref="Problem" /> without markup tags.</summary>
	public string ProblemPlain => RichText.Strip(Problem);

	/// <summary>Longer explanation of this specific problem.</summary>
	public string Summary { get; }

	/// <summary><see cref="Summary" /> without markup tags.</summary>
	public string SummaryPlain => RichText.Strip(Summary);

	public string FileName { get; } = string.Empty;
	public string FullPath { get; } = string.Empty;
	public string BasePath { get; private set; } = string.Empty;
	public string RelativePath { get; private set; } = string.Empty;
	public PathType PathType { get; }

	/// <summary>The mod the file comes from. Null means unmanaged, the game folder, or not applicable.</summary>
	public string? Mod { get; private set; }

	/// <summary>What the user can do about it.</summary>
	public string? Solution { get; internal set; }

	/// <summary><see cref="Solution" /> without markup tags.</summary>
	public string? SolutionPlain => Solution == null ? null : RichText.Strip(Solution);

	public SolutionType SolutionType { get; internal set; }

	public bool CanApplyFix =>
		HasPath && (SolutionType == SolutionType.FixHighDpi ||
		            (SolutionType == SolutionType.FixCubemapHeader && PathType == PathType.File) ||
		            (SolutionType == SolutionType.FixCubemapFlag && Title != null));

	public string? FixTooltip => SolutionType switch
	{
		SolutionType.FixHighDpi => "Set High DPI scaling override to Application",
		SolutionType.FixCubemapHeader => "Repair the cubemap flags in the DDS header",
		SolutionType.FixCubemapFlag => "Set the cubemap flag on this texture in the archive",
		_ => null,
	};

	/// <summary>A web page that helps with the solution, e.g. a mod to download.</summary>
	public string? Url { get; private set; }

	/// <summary>Extra rows for problems that are about many files at once.</summary>
	public Collection<string>? ItemList { get; private set; }

	/// <summary>Text of the button that opens <see cref="ItemList" />.</summary>
	public string ItemListLabel => Type switch
	{
		ProblemType.ModuleInvalidWorkshopObject => "Object List",
		_ => "File List",
	};

	/// <summary>Title of the window that shows <see cref="ItemList" />.</summary>
	public string ItemListTitle => Type switch
	{
		ProblemType.ModuleInvalidWorkshopObject => "Workshop Objects",
		_ => "Files",
	};

	public Severity Severity { get; }

	/// <summary>
	///     Overrides <see cref="DisplayName" /> for problems that are about many files, e.g. "212 SADD Records from 9
	///     modules".
	/// </summary>
	public string? Title { get; init; }

	/// <summary>
	///     A shorter name for lists, when <see cref="DisplayName" /> is long, e.g. the file name of a file inside an
	///     archive.
	/// </summary>
	public string? ListTitle { get; init; }

	/// <summary>What to call this problem in a list: the title, else the file name, else the problem kind.</summary>
	public string DisplayName => Title ?? (FileName.Length > 0 ? FileName : Problem);

	/// <summary>True if there's a file or folder to show in Explorer.</summary>
	public bool HasPath => FullPath.Length > 0;

	/// <summary>True if this is about a loose material file the Materials tab can open.</summary>
	public bool IsMaterialFile =>
		PathType == PathType.File && HasPath && (IsMaterialName(FullPath) || IsArchivedMaterial);

	/// <summary>True if this is about a material inside a BA2, which <see cref="Title" /> names.</summary>
	private bool IsArchivedMaterial =>
		Title != null && Path.GetExtension(FullPath).Equals(".ba2", StringComparison.OrdinalIgnoreCase) &&
		IsMaterialName(Title);

	/// <summary>What the Materials tab opens this by: the file's path, or for an archived material the archive and name.</summary>
	public string MaterialKey => IsArchivedMaterial ? $"{FullPath}::{Title!.Replace('/', '\\')}" : FullPath;

	/// <summary>True if this is about a DDS texture, loose or inside a BA2, that can be shown in the texture viewer.</summary>
	public bool IsTextureFile =>
		PathType == PathType.File && HasPath && Type != ProblemType.FileNotFound &&
		(IsDdsName(FullPath) || IsArchivedTexture);

	/// <summary>True if this is about a texture inside a BA2, which <see cref="Title" /> names.</summary>
	private bool IsArchivedTexture =>
		Title != null && Path.GetExtension(FullPath).Equals(".ba2", StringComparison.OrdinalIgnoreCase) &&
		IsDdsName(Title);

	/// <summary>Where the texture viewer can read this problem's texture from, or null if it isn't about one.</summary>
	public TextureSource? TextureSource => !IsTextureFile ? null
		: IsArchivedTexture ? TextureSource.FromArchive(FullPath, Title!)
		: TextureSource.FromFile(FullPath);

	public bool IsCritical => Severity == Severity.Critical;
	public bool IsWarning => Severity is Severity.Medium or Severity.Low;
	public bool IsInfo => Severity is Severity.NoImpact or Severity.Unknown;

	/// <summary>How to color this problem: red when critical, yellow when minor, neutral when informational.</summary>
	public StatusLevel Level => IsCritical ? StatusLevel.Bad : IsWarning ? StatusLevel.Caution : StatusLevel.Neutral;

	/// <summary>Symbol for the severity, to show beside the problem.</summary>
	public string SeverityMark => Severity switch
	{
		Severity.Critical => "❌",
		Severity.Medium or Severity.Low => "⚠️",
		_ => "ℹ️",
	};

	private static bool IsDdsName(string path) =>
		Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase);

	private static bool IsMaterialName(string path) =>
		Path.GetExtension(path) is { } ext &&
		(ext.Equals(".bgsm", StringComparison.OrdinalIgnoreCase) ||
		 ext.Equals(".bgem", StringComparison.OrdinalIgnoreCase) ||
		 ext.Equals(".json", StringComparison.OrdinalIgnoreCase));

	/// <summary>
	///     Path relative to <paramref name="basePath" />, or the full path if it lies outside it (avoids "..\..\"
	///     chains).
	/// </summary>
	private static string MakeRelative(string basePath, string fullPath)
	{
		var relative = Path.GetRelativePath(basePath, fullPath);
		return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? fullPath : relative;
	}

	/// <summary>Applies this problem's fix. Returns false if there is none or it failed.</summary>
	public bool ApplyFix() => CanApplyFix && SolutionType switch
	{
		SolutionType.FixHighDpi => Game.ApplyHighDpiFix(FullPath),
		SolutionType.FixCubemapHeader => TextureRepair.FixCubemapHeader(FullPath),
		SolutionType.FixCubemapFlag => TextureRepair.SetArchiveCubemapFlag(FullPath, Title!),
		_ => false,
	};

	/// <summary>Opens Explorer at the file or folder this problem is about.</summary>
	public bool Reveal() => HasPath && Utilities.RevealInExplorer(FullPath);

	public static string Describe(ProblemType type)
	{
		return type switch
		{
			ProblemType.JunkFile => "Junk File",
			ProblemType.UnexpectedFormat => "Unexpected Format",
			ProblemType.LoosePrevis => "Loose Previs",
			ProblemType.AnimTextDataFolder => "Loose AnimTextData",
			ProblemType.InvalidArchive => "Invalid Archive",
			ProblemType.InvalidModule => "Invalid Module",
			ProblemType.InvalidArchiveName => "Invalid Archive Name",
			ProblemType.F4SEOverride => "F4SE Script Override",
			ProblemType.FileNotFound => "File Not Found",
			ProblemType.WrongVersion => "Wrong Version",
			ProblemType.LimitExceeded => "Limit Exceeded",
			ProblemType.NoModManager => "No Mod Manager",
			ProblemType.UnknownGameVersion => "Unknown Game Version",
			ProblemType.RaceSubgraphs => "Race Subgraph Record Count",
			ProblemType.InvalidTexture => "Invalid Texture Header",
			ProblemType.TextureCubemap => "Cubemap Mismatch",
			ProblemType.TextureDimensions => "Invalid Texture Size",
			ProblemType.TextureMipmaps => "Invalid Mipmaps",
			ProblemType.TextureWrongFormat => "Wrong Texture Format",
			ProblemType.TextureMissingChannel => "Missing Channel",
			ProblemType.TextureNonStandardFormat => "Non-Standard Format",
			ProblemType.TextureUnneededAlpha => "Unneeded Alpha Channel",
			ProblemType.TextureSwappedChannels => "Swapped Red/Green",
			ProblemType.TextureIncompleteData => "Incomplete Pixel Data",
			ProblemType.TextureExtraData => "Extra Pixel Data",
			ProblemType.TextureName => "Invalid Texture Name",
			ProblemType.FileCopy => "Accidental Copy",
			ProblemType.EmptyFile => "Empty File",
			ProblemType.InvalidMaterial => "Invalid Material",
			ProblemType.MaterialNotMaterial => "Not a Material",
			ProblemType.MaterialJson => "JSON Material",
			ProblemType.MaterialWrongVersion => "Wrong Material Version",
			ProblemType.MaterialWrongExtension => "Wrong Material Extension",
			ProblemType.MaterialLeftover => "Leftover Material",
			ProblemType.MaterialMissingTexture => "Missing Texture",
			ProblemType.MaterialTextureExtension => "Texture Missing .dds Extension",
			ProblemType.MaterialTextureNotDds => "Texture Isn't DDS",
			ProblemType.MaterialCubemap => "Slot Cubemap Mismatch",
			ProblemType.MaterialWrongFormat => "Wrong Format for Slot",
			ProblemType.MaterialMissingChannel => "Missing Channel for Slot",
			ProblemType.MaterialNonStandardFormat => "Non-Standard Format for Slot",
			ProblemType.MaterialUnneededAlpha => "Unneeded Alpha for Slot",
			ProblemType.MaterialMissingAlpha => "Missing Alpha Channel",
			ProblemType.MaterialSlotMismatch => "Texture Slot Mismatch",
			ProblemType.MaterialBlendNoDecal => "Alpha Blend Without Decal",
			ProblemType.MaterialUnusedTexture => "Unused Matching Texture",
			ProblemType.MaterialOptionMismatch => "Option and Texture Mismatch",
			ProblemType.MaterialOptionConflict => "Conflicting Options",
			ProblemType.Configuration => "Configuration",
			ProblemType.ScanError => "Scan Error",
			ProblemType.IncompatibleMod => "Incompatible Mod",
			ProblemType.BadModFile => "Known Broken File",
			ProblemType.ModuleMissingMaster => "Missing Master",
			ProblemType.ModuleInvalidWorkshopObject => "Invalid Workshop Object",
			_ => "Problem",
		};
	}
}
