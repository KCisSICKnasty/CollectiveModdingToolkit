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
using System.Threading.Tasks;
using CollectiveModdingToolkit.Materials;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CollectiveModdingToolkit.ViewModels;

/// <summary>A material open for editing: its values, whether they've changed, and how to save them.</summary>
public sealed partial class MaterialDocument : ObservableObject
{
	private readonly List<MaterialFieldViewModel> _fields;

	private MaterialDocument(string path, MaterialFile file, MaterialFormat sourceFormat)
	{
		Path = path;
		File = file;
		SourceFormat = sourceFormat;
		Version = (int)file.Version;
		_fields =
		[
			.. file.Fields.Select(f => new MaterialFieldViewModel(file, f, OnEdited,
				() => TexturePicker?.Invoke() ?? Task.FromResult<string?>(null),
				() => MaterialPicker?.Invoke() ?? Task.FromResult<string?>(null))),
		];
		RebuildGroups();
	}

	/// <summary>Asks the user for a texture and returns its path as a material stores it. Null if canceled.</summary>
	public Func<Task<string?>>? TexturePicker { get; set; }

	/// <summary>Asks the user for a material and returns its path as a material stores it. Null if canceled.</summary>
	public Func<Task<string?>>? MaterialPicker { get; set; }

	/// <summary>Where the material was read from, and where Save writes it.</summary>
	public string Path { get; private set; }

	/// <summary>The archive the material was read from, or null if it was a loose file (or has since been saved).</summary>
	public string? ArchivePath { get; private set; }

	/// <summary>The material's path below Data when it came from an archive.</summary>
	public string? ArchiveRelative { get; private set; }

	public bool IsArchived => ArchivePath != null;

	public string FileName => System.IO.Path.GetFileName(ArchiveRelative ?? Path);

	public MaterialFile File { get; }

	/// <summary>The format the file was in on disk. Saving always writes binary.</summary>
	public MaterialFormat SourceFormat { get; }

	/// <summary>The sections to show, holding only the fields the file's version stores.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<MaterialGroupViewModel> Groups { get; private set; } = [];

	/// <summary>True to show the fields every material has, false to show the ones specific to its type.</summary>
	public bool ShowGeneral
	{
		get;
		set
		{
			if (field == value) return;

			field = value;
			RebuildGroups();
		}
	} = true;

	[ObservableProperty] public partial bool IsDirty { get; private set; }

	/// <summary>Every version the editor exposes in UI.</summary>
	public static IReadOnlyList<int> VersionOptions { get; } = [2, 1, 22, 21, 20];

	[ObservableProperty] public partial int Version { get; set; }

	public string TypeName => File.Signature;

	/// <summary>The label of the type-specific section: BGEM files are effects, BGSM files are materials.</summary>
	public string SpecificLabel => File is Bgem ? "Effect" : "Material";

	public string SpecificToolTip => File is Bgem ? "Affects only BGEM files." : "Affects only BGSM files.";

	public bool IsFallout4Format => File.IsFallout4Format;

	/// <summary>A line about what the file is, e.g. "BGSM v2 (Fallout 4)".</summary>
	public string Description =>
		$"{File.Signature} v{File.Version} ({(File.IsFallout4Format ? "Fallout 4" : "Fallout 76")})"
		+ (SourceFormat == MaterialFormat.Json ? ", read from JSON" : string.Empty);

	/// <summary>An in-memory sample material for the XAML previewer.</summary>
	internal static MaterialDocument CreateDesignSample() =>
		new(@"C:\Games\Fallout 4\Data\Materials\Armor\CombatArmor\CombatArmor.bgsm", new Bgsm
		{
			Version = 2,
			TileU = true,
			TileV = true,
			UScale = 1,
			VScale = 1,
			Alpha = 1,
			ZBufferWrite = true,
			ZBufferTest = true,
			DiffuseTexture = @"Armor\CombatArmor\CombatArmor_d.dds",
			NormalTexture = @"Armor\CombatArmor\CombatArmor_n.dds",
			SmoothSpecTexture = @"Armor\CombatArmor\CombatArmor_s.dds",
			SpecularEnabled = true,
			SpecularMult = 1.5f,
			Smoothness = 0.8f,
			RimLighting = true,
			CastShadows = true,
			ReceiveShadows = true,
		}, MaterialFormat.Binary);

	/// <summary>Reads a material from disk.</summary>
	/// <exception cref="InvalidDataException">The file isn't a valid material.</exception>
	/// <exception cref="IOException">The file can't be read.</exception>
	public static MaterialDocument Load(string path)
	{
		var data = System.IO.File.ReadAllBytes(path);
		var format = MaterialLoader.Inspect(data).Format;
		return new MaterialDocument(path, MaterialLoader.Parse(data, System.IO.Path.GetFileName(path)), format);
	}

	/// <summary>Reads a material that was extracted from an archive. It can only be saved elsewhere.</summary>
	/// <param name="data">The material file's bytes.</param>
	/// <param name="key">Identifies the material in the list. Stands in for a path until the material is saved.</param>
	/// <param name="archivePath">The archive it came from.</param>
	/// <param name="relative">Its path below Data.</param>
	/// <exception cref="InvalidDataException">The data isn't a valid material.</exception>
	public static MaterialDocument LoadArchived(byte[] data, string key, string archivePath, string relative)
	{
		var format = MaterialLoader.Inspect(data).Format;
		var name = System.IO.Path.GetFileName(relative);
		return new MaterialDocument(key, MaterialLoader.Parse(data, name), format)
		{
			ArchivePath = archivePath, ArchiveRelative = relative,
		};
	}

	/// <summary>Writes the material as binary, in place so hard links and virtual file systems stay intact.</summary>
	/// <param name="path">Where to write, or null for <see cref="Path" />.</param>
	public void Save(string? path = null)
	{
		// Serialize first so a failure can't leave a half-written file.
		var target = path ?? Path;
		if (IsArchived && path == null) throw new IOException("Materials in an archive can't be saved in place.");

		var bytes = File.Write();
		System.IO.File.WriteAllBytes(target, bytes);
		Path = target;
		ArchivePath = null;
		ArchiveRelative = null;
		OnPropertyChanged(nameof(IsArchived));
		OnPropertyChanged(nameof(Path));
		OnPropertyChanged(nameof(FileName));
		IsDirty = false;
	}

	/// <summary>Switches to a Fallout 4 version, which drops values only newer versions store.</summary>
	public void ConvertToFallout4()
	{
		Version = (int)MaterialFile.MaxFallout4Version;
	}

	partial void OnVersionChanged(int value)
	{
		var version = (uint)value;
		if (version == File.Version) return;

		File.Version = version;
		foreach (var field in _fields) field.Refresh();

		RebuildGroups();
		OnPropertyChanged(nameof(Description));
		OnPropertyChanged(nameof(IsFallout4Format));
		IsDirty = true;
	}

	private void OnEdited() => IsDirty = true;

	private void RebuildGroups() =>
		Groups =
		[
			.. _fields.Where(f => f.AppliesToVersion && f.IsCommon == ShowGeneral)
				.GroupBy(f => f.Group)
				.Select(g => new MaterialGroupViewModel(g.Key, [.. g])),
		];
}
