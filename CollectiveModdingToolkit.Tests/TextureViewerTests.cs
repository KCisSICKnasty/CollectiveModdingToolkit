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
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CollectiveModdingToolkit.Imaging;
using CollectiveModdingToolkit.Models.FileTypes;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public sealed class TextureViewerTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "cmt-texture-tests-" + Guid.NewGuid().ToString("N"));

	public TextureViewerTests() => Directory.CreateDirectory(_folder);

	public void Dispose() => Directory.Delete(_folder, true);

	/// <summary>A DDS with a DX10 header.</summary>
	private static byte[] Dx10Dds(uint format, int width, int height, int mips, byte[] pixels)
	{
		var header = new byte[148];
		"DDS "u8.CopyTo(header);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 124);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), (uint)height);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), (uint)width);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), (uint)mips);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(76), 32);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(80), 4);
		"DX10"u8.CopyTo(header.AsSpan(84));
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(128), format);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(132), 3);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(140), 1);
		return [.. header, .. pixels];
	}

	/// <summary>A DDS with a legacy header and a FourCC.</summary>
	private static byte[] FourCCDds(string fourCC, int width, int height, byte[] pixels)
	{
		var header = new byte[128];
		"DDS "u8.CopyTo(header);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 124);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), (uint)height);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), (uint)width);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(76), 32);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(80), 4);
		Encoding.ASCII.GetBytes(fourCC).CopyTo(header.AsSpan(84));
		return [.. header, .. pixels];
	}

	/// <summary>A DDS with a legacy header and uncompressed pixels described by masks.</summary>
	private static byte[] MaskedDds(int width, int height, uint flags, uint bits, uint r, uint g, uint b, uint a,
		byte[] pixels)
	{
		var header = new byte[128];
		"DDS "u8.CopyTo(header);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 124);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), (uint)height);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), (uint)width);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(76), 32);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(80), flags);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(88), bits);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(92), r);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(96), g);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(100), b);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(104), a);
		return [.. header, .. pixels];
	}

	[Fact]
	public void Bc1DecodesColorAndHasNoAlpha()
	{
		// Both endpoints differ, every index selects the first: pure red.
		byte[] block = [0x00, 0xF8, 0xE0, 0x07, 0, 0, 0, 0];
		var image = TextureImage.Parse(FourCCDds("DXT1", 4, 4, block));

		Assert.Equal(ChannelSet.Rgb, image.Channels);
		var level = image.Decode(0);
		Assert.Equal((4, 4), (level.Width, level.Height));
		Assert.Equal([255, 0, 0, 255], level.Rgba[..4]);
	}

	[Fact]
	public void Bc5HasOnlyRedAndGreen()
	{
		// Red block is all 200, green block all 100 (both endpoints equal, every index 0).
		byte[] block = [200, 200, 0, 0, 0, 0, 0, 0, 100, 100, 0, 0, 0, 0, 0, 0];
		var image = TextureImage.Parse(Dx10Dds(83, 4, 4, 1, block));

		Assert.Equal(ChannelSet.Red | ChannelSet.Green, image.Channels);
		Assert.Contains("BC5_UNORM", image.FormatName);
		Assert.Equal([200, 100, 0, 255], image.Decode(0).Rgba[..4]);
	}

	[Fact]
	public void Bc4HasOnlyRed()
	{
		byte[] block = [50, 50, 0, 0, 0, 0, 0, 0];
		var image = TextureImage.Parse(FourCCDds("ATI1", 4, 4, block));

		Assert.Equal(ChannelSet.Red, image.Channels);
		Assert.Equal([50, 0, 0, 255], image.Decode(0).Rgba[..4]);
	}

	[Fact]
	public void Bc3HasAlpha()
	{
		// Alpha block: both endpoints 77, every index 0. Color block: pure green.
		byte[] block = [77, 77, 0, 0, 0, 0, 0, 0, 0xE0, 0x07, 0xE0, 0x07, 0, 0, 0, 0];
		var image = TextureImage.Parse(Dx10Dds(77, 4, 4, 1, block));

		Assert.Equal(ChannelSet.All, image.Channels);
		Assert.Equal([0, 255, 0, 77], image.Decode(0).Rgba[..4]);
	}

	[Fact]
	public void Bc6AndBc7Decode()
	{
		// All zero bits are a valid BC6H mode and an invalid BC7 mode; neither should throw.
		var bc6 = TextureImage.Parse(Dx10Dds(95, 4, 4, 1, new byte[16]));
		Assert.Equal(ChannelSet.Rgb, bc6.Channels);
		Assert.Equal(64, bc6.Decode(0).Rgba.Length);

		var bc7 = TextureImage.Parse(Dx10Dds(98, 4, 4, 1, new byte[16]));
		Assert.Equal(ChannelSet.All, bc7.Channels);
		Assert.Equal(64, bc7.Decode(0).Rgba.Length);
	}

	[Fact]
	public void UncompressedDx10FormatsDecode()
	{
		// B8G8R8A8: blue 1, green 2, red 3, alpha 4.
		var bgra = TextureImage.Parse(Dx10Dds(87, 1, 1, 1, [1, 2, 3, 4]));
		Assert.Equal(ChannelSet.All, bgra.Channels);
		Assert.Equal([3, 2, 1, 4], bgra.Decode(0).Rgba);

		// B8G8R8X8 has no alpha.
		var bgrx = TextureImage.Parse(Dx10Dds(88, 1, 1, 1, [1, 2, 3, 0]));
		Assert.Equal(ChannelSet.Rgb, bgrx.Channels);
		Assert.Equal([3, 2, 1, 255], bgrx.Decode(0).Rgba);

		// R8_UNORM is red only; A8_UNORM alpha only.
		Assert.Equal(ChannelSet.Red, TextureImage.Parse(Dx10Dds(61, 1, 1, 1, [9])).Channels);
		Assert.Equal(ChannelSet.Alpha, TextureImage.Parse(Dx10Dds(65, 1, 1, 1, [9])).Channels);

		// R16G16B16A16_FLOAT: 1.0 is 0x3C00, 0.5 is 0x3800.
		var half = TextureImage.Parse(Dx10Dds(10, 1, 1, 1, [0x00, 0x3C, 0x00, 0x38, 0, 0, 0x00, 0x3C]));
		Assert.Equal([255, 128, 0, 255], half.Decode(0).Rgba);
	}

	[Fact]
	public void LegacyMaskedFormatsDecode()
	{
		// 24-bit BGR.
		var rgb = TextureImage.Parse(MaskedDds(1, 1, 0x40, 24, 0xFF0000, 0xFF00, 0xFF, 0, [10, 20, 30]));
		Assert.Equal(ChannelSet.Rgb, rgb.Channels);
		Assert.Equal([30, 20, 10, 255], rgb.Decode(0).Rgba);

		// 32-bit ARGB.
		var argb = TextureImage.Parse(MaskedDds(1, 1, 0x41, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000,
			[10, 20, 30, 40]));
		Assert.Equal(ChannelSet.All, argb.Channels);
		Assert.Equal([30, 20, 10, 40], argb.Decode(0).Rgba);

		// 8-bit luminance.
		var luminance = TextureImage.Parse(MaskedDds(1, 1, 0x20000, 8, 0xFF, 0, 0, 0, [77]));
		Assert.Equal(ChannelSet.Red, luminance.Channels);
	}

	[Fact]
	public void MipLevelsAreLaidOutInOrder()
	{
		// 4x4, 2x2 and 1x1 RGBA8 levels, each filled with its own value.
		byte[] pixels = [.. Fill(16, 1), .. Fill(4, 2), .. Fill(1, 3)];
		var image = TextureImage.Parse(Dx10Dds(28, 4, 4, 3, pixels));

		Assert.Equal([(4, 4), (2, 2), (1, 1)], image.Levels.Select(static l => (l.Width, l.Height)));
		Assert.False(image.IsTruncated);
		Assert.Equal(1, image.Decode(0).Rgba[0]);
		Assert.Equal(2, image.Decode(1).Rgba[0]);
		Assert.Equal(3, image.Decode(2).Rgba[0]);

		static byte[] Fill(int pixelCount, byte value) => Enumerable.Repeat(value, pixelCount * 4).ToArray();
	}

	[Fact]
	public void NoDeclaredMipsStillShowsTheImage()
	{
		var image = TextureImage.Parse(Dx10Dds(28, 2, 2, 0, new byte[16]));
		Assert.Single(image.Levels);
		Assert.Equal(0u, image.Header.MipMapCount);
	}

	[Fact]
	public void TruncatedDataIsReportedAndStillDecodes()
	{
		var image = TextureImage.Parse(Dx10Dds(28, 4, 4, 1, new byte[20]));
		Assert.True(image.IsTruncated);
		Assert.Equal(64, image.Decode(0).Rgba.Length);
	}

	[Fact]
	public void UnknownFormatsCanBeDescribedButNotDecoded()
	{
		var image = TextureImage.Parse(Dx10Dds(199, 4, 4, 1, new byte[64]));
		Assert.False(image.CanDecode);
		Assert.Equal(ChannelSet.None, image.Channels);
		Assert.Throws<InvalidDataException>(() => image.Decode(0));
	}

	[Fact]
	public void NotADdsIsRejected() =>
		Assert.Throws<InvalidDataException>(static () => TextureImage.Parse(new byte[200]));

	[Fact]
	public void LooseFilesAreRead()
	{
		var path = Path.Combine(_folder, "loose.dds");
		var file = Dx10Dds(28, 1, 1, 1, [1, 2, 3, 4]);
		File.WriteAllBytes(path, file);

		var source = TextureSource.FromFile(path);
		Assert.False(source.IsArchived);
		Assert.Equal("loose.dds", source.Name);
		Assert.Equal(file, source.ReadAll());
	}

	[Fact]
	public void GeneralArchivesHoldWholeFiles()
	{
		var dds = Dx10Dds(28, 1, 1, 1, [1, 2, 3, 4]);
		foreach (var compressed in new[] { false, true })
		{
			var archive = Path.Combine(_folder, $"general-{compressed}.ba2");
			File.WriteAllBytes(archive, BuildGeneralArchive(@"textures\a\b_d.dds", dds, compressed));

			var source = TextureSource.FromArchive(archive, "Textures/A/B_D.dds");
			Assert.True(source.IsArchived);
			Assert.Equal("B_D.dds", source.Name);
			Assert.Equal(dds, source.ReadAll());
		}
	}

	[Fact]
	public void TextureArchivesHoldPixelsOnly()
	{
		// 4x4 RGBA8 with 2 mips: 64 + 16 bytes, split into a chunk per mip.
		byte[] top = Enumerable.Repeat((byte)7, 64).ToArray();
		byte[] second = Enumerable.Repeat((byte)9, 16).ToArray();
		var archive = Path.Combine(_folder, "textures.ba2");
		File.WriteAllBytes(archive, BuildTextureArchive(@"textures\a\b_d.dds", 4, 4, 2, 28, top, second));

		var source = TextureSource.FromArchive(archive, @"textures\a\b_d.dds");
		var image = TextureImage.Parse(source.ReadAll());

		Assert.Equal(ChannelSet.All, image.Channels);
		Assert.Equal(2, image.Levels.Count);
		Assert.Equal(7, image.Decode(0).Rgba[0]);
		Assert.Equal(9, image.Decode(1).Rgba[0]);
	}

	[Fact]
	public void MissingArchiveEntriesAreReported()
	{
		var archive = Path.Combine(_folder, "general.ba2");
		File.WriteAllBytes(archive, BuildGeneralArchive(@"textures\a.dds", Dx10Dds(28, 1, 1, 1, new byte[4]), false));

		Assert.Throws<FileNotFoundException>(() =>
			TextureSource.FromArchive(archive, @"textures\other.dds").ReadAll());
	}

	private static byte[] BuildGeneralArchive(string name, byte[] data, bool compress)
	{
		var stored = data;
		if (compress)
		{
			using MemoryStream packed = new();
			using (ZLibStream zlib = new(packed, CompressionLevel.Optimal, true))
			{
				zlib.Write(data);
			}

			stored = packed.ToArray();
		}

		using MemoryStream stream = new();
		using BinaryWriter writer = new(stream, Encoding.Latin1);
		var dataOffset = 24 + 36;
		var nameOffset = dataOffset + stored.Length;
		writer.Write("BTDX"u8);
		writer.Write(1u);
		writer.Write("GNRL"u8);
		writer.Write(1u);
		writer.Write((ulong)nameOffset);

		writer.Write(0u); // name hash
		writer.Write(0u); // extension
		writer.Write(0u); // directory hash
		writer.Write(0u); // flags
		writer.Write((ulong)dataOffset);
		writer.Write(compress ? (uint)stored.Length : 0u);
		writer.Write((uint)data.Length);
		writer.Write(0xBAADF00Du);

		writer.Write(stored);
		writer.Write((ushort)name.Length);
		writer.Write(Encoding.Latin1.GetBytes(name));
		return stream.ToArray();
	}

	private static byte[] BuildTextureArchive(string name, int width, int height, int mips, byte format,
		params byte[][] chunks)
	{
		using MemoryStream stream = new();
		using BinaryWriter writer = new(stream, Encoding.Latin1);
		var recordSize = 24 + chunks.Length * 24;
		var dataOffset = 24 + recordSize;
		var nameOffset = dataOffset + chunks.Sum(static c => c.Length);
		writer.Write("BTDX"u8);
		writer.Write(1u);
		writer.Write("DX10"u8);
		writer.Write(1u);
		writer.Write((ulong)nameOffset);

		writer.Write(0u); // name hash
		writer.Write(0u); // extension
		writer.Write(0u); // directory hash
		writer.Write((byte)0);
		writer.Write((byte)chunks.Length);
		writer.Write((ushort)24);
		writer.Write((ushort)height);
		writer.Write((ushort)width);
		writer.Write((byte)mips);
		writer.Write(format);
		writer.Write((ushort)0);

		long offset = dataOffset;
		for (var i = 0; i < chunks.Length; i++)
		{
			writer.Write((ulong)offset);
			writer.Write(0u);
			writer.Write((uint)chunks[i].Length);
			writer.Write((ushort)i);
			writer.Write((ushort)i);
			writer.Write(0xBAADF00Du);
			offset += chunks[i].Length;
		}

		foreach (var chunk in chunks) writer.Write(chunk);

		writer.Write((ushort)name.Length);
		writer.Write(Encoding.Latin1.GetBytes(name));
		return stream.ToArray();
	}
}
