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
using System.Linq;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CollectiveModdingToolkit.ViewModels;

/// <summary>A checkbox for one kind of problem the scanner can report.</summary>
public sealed class ProblemToggle(ProblemType type)
{
	public ProblemType Type { get; } = type;

	public string Header { get; } = ProblemInfo.Describe(type);

	public bool IsEnabled
	{
		get => AppSettings.Current.IsProblemEnabled(Type);
		set => AppSettings.Current.SetProblemEnabled(Type, value);
	}
}

/// <summary>A checkbox for one junk file name or extension.</summary>
public sealed class JunkToggle(string pattern)
{
	// A single underscore in a header is an access key marker and gets hidden, so double it.
	public string Header { get; } = pattern.Replace("_", "__", StringComparison.Ordinal);

	public bool IsEnabled
	{
		get => AppSettings.Current.IsJunkEnabled(pattern);
		set => AppSettings.Current.SetJunkEnabled(pattern, value);
	}
}

public sealed partial class SettingsViewModel(IShellService shell, UpdateViewModel update) : ViewModelBase
{
	public const int ScannerSection = 1;

	/// <summary>
	///     Problem types with no checkbox of their own: they are covered by another scan option,
	///     are not reported by the scanner, or cannot be switched off. Every other type must be in a list above.
	/// </summary>
	internal static readonly IReadOnlySet<ProblemType> NotToggleable = new HashSet<ProblemType>
	{
		ProblemType.Unknown, ProblemType.ScanError, ProblemType.UnexpectedFormat, ProblemType.JunkFile,
		ProblemType.LoosePrevis, ProblemType.AnimTextDataFolder, ProblemType.F4SEOverride,
		ProblemType.RaceSubgraphs, ProblemType.IncompatibleMod, ProblemType.BadModFile,
		ProblemType.WrongVersion, ProblemType.LimitExceeded, ProblemType.NoModManager,
		ProblemType.UnknownGameVersion, ProblemType.FileNotFound, ProblemType.Configuration,
	};

	/// <summary>Design-time only.</summary>
	public SettingsViewModel() : this(new ShellService(), new UpdateViewModel())
	{
	}

	public static AppSettings Settings => AppSettings.Current;

	public UpdateViewModel Update { get; } = update;

	/// <summary>Index of the selected sub-tab. 0 is General, 1 is Scanner.</summary>
	[ObservableProperty]
	public partial int SelectedSection { get; set; }

	/// <summary>Kinds of problem reported on a texture itself.</summary>
	public IReadOnlyList<ProblemToggle> TextureProblems { get; } = Toggles(
		ProblemType.InvalidTexture, ProblemType.TextureCubemap, ProblemType.TextureDimensions,
		ProblemType.TextureMipmaps, ProblemType.TextureWrongFormat, ProblemType.TextureMissingChannel,
		ProblemType.TextureNonStandardFormat, ProblemType.TextureUnneededAlpha, ProblemType.TextureSwappedChannels,
		ProblemType.TextureIncompleteData, ProblemType.TextureExtraData, ProblemType.TextureName);

	/// <summary>Kinds of problem reported on any file, which no other scan option covers.</summary>
	public IReadOnlyList<ProblemToggle> FileProblems { get; } = Toggles(
		ProblemType.EmptyFile, ProblemType.FileCopy);

	/// <summary>File names reported as junk.</summary>
	public IReadOnlyList<JunkToggle> JunkNames { get; } =
		[.. Scanner.JunkFileNames.Select(static n => new JunkToggle(n))];

	/// <summary>File extensions reported as junk.</summary>
	public IReadOnlyList<JunkToggle> JunkExtensions { get; } =
		[.. Scanner.JunkFileExtensions.Select(static e => new JunkToggle(e))];

	/// <summary>Kinds of problem reported on a material or how it uses textures.</summary>
	public IReadOnlyList<ProblemToggle> MaterialProblems { get; } = Toggles(
		ProblemType.InvalidMaterial, ProblemType.MaterialNotMaterial,
		ProblemType.MaterialJson, ProblemType.MaterialWrongVersion, ProblemType.MaterialWrongExtension,
		ProblemType.MaterialLeftover, ProblemType.MaterialMissingTexture, ProblemType.MaterialTextureExtension,
		ProblemType.MaterialTextureNotDds, ProblemType.MaterialCubemap, ProblemType.MaterialWrongFormat,
		ProblemType.MaterialMissingChannel, ProblemType.MaterialNonStandardFormat,
		ProblemType.MaterialUnneededAlpha, ProblemType.MaterialMissingAlpha, ProblemType.MaterialSlotMismatch,
		ProblemType.MaterialBlendNoDecal, ProblemType.MaterialUnusedTexture,
		ProblemType.MaterialOptionMismatch, ProblemType.MaterialOptionConflict);

	/// <summary>Kinds of problem reported on a module.</summary>
	public IReadOnlyList<ProblemToggle> ModuleProblems { get; } = Toggles(
		ProblemType.InvalidModule, ProblemType.ModuleMissingMaster, ProblemType.ModuleInvalidWorkshopObject);

	/// <summary>Kinds of problem about archives, which no other scan option covers.</summary>
	public IReadOnlyList<ProblemToggle> ArchiveProblems { get; } = Toggles(
		ProblemType.InvalidArchive, ProblemType.InvalidArchiveName);

	internal IEnumerable<ProblemToggle> AllProblemToggles =>
		TextureProblems.Concat(FileProblems).Concat(MaterialProblems).Concat(ModuleProblems).Concat(ArchiveProblems);

	private static List<ProblemToggle> Toggles(params ProblemType[] types) =>
		[.. types.Select(static t => new ProblemToggle(t))];

	[RelayCommand]
	private void ShowLogFile() => shell.Reveal(AppPaths.LogFile);

	[RelayCommand]
	private void ShowSettingsFile() => shell.Reveal(AppPaths.SettingsFile);
}
