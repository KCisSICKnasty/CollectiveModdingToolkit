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
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Services;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

/// <summary>Archive2 writes the cubemap flags of extracted DDS files into the wrong header field.</summary>
public sealed class CubemapRepairTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "cmt-cubemap-tests-" + Guid.NewGuid().ToString("N"));

	public CubemapRepairTests() => Directory.CreateDirectory(_folder);

	public void Dispose() => Directory.Delete(_folder, true);

	private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Cubemap", name);

	private static DDS Read(string path)
	{
		DDS dds = new(Path.GetFileName(path), path, null);
		dds.ReadHeader();
		return dds;
	}

	private string CopyBad()
	{
		var path = Path.Combine(_folder, "bad_cubemap.dds");
		File.Copy(Fixture("bad_cubemap.dds"), path);
		return path;
	}

	[Fact]
	public void DamagedCubemapIsReportedWithAFix()
	{
		var path = Fixture("bad_cubemap.dds");
		var issues = TextureChecker.Check(Read(path), @"textures\cubemaps\bad_cubemap.dds", new FileInfo(path).Length);

		var issue = Assert.Single(issues);
		Assert.Equal(ProblemType.TextureCubemap, issue.Type);
		Assert.Equal(SolutionType.FixCubemapHeader, issue.Fix);
	}

	[Fact]
	public void GoodCubemapIsNotDamaged()
	{
		var path = Fixture("good_cubemap.dds");
		Assert.False(TextureChecker.IsDamagedCubemap(Read(path), new FileInfo(path).Length));
		Assert.DoesNotContain(
			TextureChecker.Check(Read(path), @"textures\cubemaps\good_cubemap_e.dds", new FileInfo(path).Length),
			static i => i.Fix != null);
	}

	[Fact]
	public void FixProducesTheGoodFileAndABackup()
	{
		var path = CopyBad();
		Assert.True(TextureRepair.FixCubemapHeader(path));

		Assert.Equal(File.ReadAllBytes(Fixture("good_cubemap.dds")), File.ReadAllBytes(path));
		Assert.Equal(File.ReadAllBytes(Fixture("bad_cubemap.dds")), File.ReadAllBytes(path + ".bak"));
	}

	[Fact]
	public void FixLeavesGoodFilesAlone()
	{
		var path = Path.Combine(_folder, "good_cubemap.dds");
		File.Copy(Fixture("good_cubemap.dds"), path);

		Assert.False(TextureRepair.FixCubemapHeader(path));
		Assert.Equal(File.ReadAllBytes(Fixture("good_cubemap.dds")), File.ReadAllBytes(path));
		Assert.False(File.Exists(path + ".bak"));
	}

	[Fact]
	public void TruncatedFileIsNotTouched()
	{
		var path = CopyBad();
		var bytes = File.ReadAllBytes(path);
		File.WriteAllBytes(path, bytes.Take(bytes.Length - 696).ToArray());

		Assert.False(TextureRepair.FixCubemapHeader(path));
		Assert.False(File.Exists(path + ".bak"));
	}

	[Theory]
	[InlineData("bad_cubemap.dds", "good_cubemap.dds")]
	[InlineData("bad_cubemap_dx10.dds", "good_cubemap_dx10.dds")]
	public void FixRepairsLegacyAndDx10Headers(string bad, string good)
	{
		var path = Path.Combine(_folder, bad);
		File.Copy(Fixture(bad), path);
		Assert.True(TextureChecker.IsDamagedCubemap(Read(path), new FileInfo(path).Length));

		Assert.True(TextureRepair.FixCubemapHeader(path));

		// Archive2 also drops a DX10 header's alpha mode (miscFlags2), which isn't part of the repair.
		var expected = File.ReadAllBytes(Fixture(good));
		var actual = File.ReadAllBytes(path);
		if (expected.Length > 144) expected[144] = actual[144] = 0;
		Assert.Equal(expected, actual);
	}

	private string CopyArchive(string name)
	{
		var path = Path.Combine(_folder, name);
		File.Copy(Fixture(name), path);
		return path;
	}

	private static List<TextureIssue> CheckArchived(string path)
	{
		var file = Ba2Reader.Read(path).Single();
		var header = Ba2Reader.BuildDdsHeader(file);
		DDS dds = new("cube_e.dds", path, null);
		dds.ReadHeader(header);
		return TextureChecker.Check(dds, file.Path.Replace('/', '\\'), header.Length + file.UnpackedSize);
	}

	[Fact]
	public void MissingArchiveFlagIsReportedAndFixed()
	{
		var path = CopyArchive("flag_missing.ba2");
		var issue = Assert.Single(CheckArchived(path), static i => i.Fix == SolutionType.FixCubemapFlag);
		Assert.Equal(ProblemType.TextureCubemap, issue.Type);

		var entry = Ba2Reader.Read(path).Single();
		Assert.True(TextureRepair.SetArchiveCubemapFlag(path, entry.Path));

		// Only the flags byte changes, and the result is the archive Archive2 wrote from the good file.
		Assert.Equal(File.ReadAllBytes(Fixture("good_cubemap.ba2")), File.ReadAllBytes(path));
		Assert.True(Ba2Reader.Read(path).Single().IsCubemap);
		Assert.Equal(File.ReadAllBytes(Fixture("flag_missing.ba2")), File.ReadAllBytes(path + ".bak"));
	}

	[Fact]
	public void GoodArchiveIsLeftAlone()
	{
		var path = CopyArchive("good_cubemap.ba2");
		Assert.DoesNotContain(CheckArchived(path), static i => i.Fix != null);
		Assert.False(TextureRepair.SetArchiveCubemapFlag(path, Ba2Reader.Read(path).Single().Path));
		Assert.False(File.Exists(path + ".bak"));
	}

	[Fact]
	public void Archive2ArchiveWithLostFacesIsNotFixable()
	{
		var path = CopyArchive("archive2_lost_faces.ba2");
		Assert.DoesNotContain(CheckArchived(path), static i => i.Fix != null);
		Assert.False(TextureRepair.SetArchiveCubemapFlag(path, Ba2Reader.Read(path).Single().Path));
		Assert.Equal(File.ReadAllBytes(Fixture("archive2_lost_faces.ba2")), File.ReadAllBytes(path));
	}
}
