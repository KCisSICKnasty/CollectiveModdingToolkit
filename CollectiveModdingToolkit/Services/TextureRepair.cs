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
using System.Linq;
using CollectiveModdingToolkit.Models.FileTypes;

namespace CollectiveModdingToolkit.Services;

/// <summary>Repairs for damaged DDS files.</summary>
public static class TextureRepair
{
	private const int CapsOffset = 108;
	private const int Caps2Offset = 112;
	private const uint CapsTexture = 0x1000;
	private const uint CapsMisplaced = 0xFE00;
	private const uint Caps2Cubemap = 0xFE00; // CUBEMAP | POSITIVEX..NEGATIVEZ

	/// <summary>
	///     Sets the cubemap flag on a texture whose archive record holds six faces of data but isn't flagged.
	///     Only one byte is changed.
	///     Returns false if the texture isn't found or doesn't match.
	/// </summary>
	internal static bool SetArchiveCubemapFlag(string archivePath, string innerPath)
	{
		try
		{
			var wanted = innerPath.Replace('/', '\\');
			var entry = Ba2Reader.Read(archivePath).FirstOrDefault(e => e.IsTexture && !e.IsCubemap &&
				e.Path.Replace('/', '\\').Equals(wanted, StringComparison.OrdinalIgnoreCase));
			if (entry == null || entry.FlagsOffset == 0)
				return false;

			// Same six-face test the scanner uses, from a header built for a plain texture.
			DDS dds = new(Path.GetFileName(entry.Path), archivePath, null);
			var header = Ba2Reader.BuildDdsHeader(entry);
			dds.ReadHeader(header);
			if (dds.IsReadable != true || !TextureChecker.HasSixFaces(dds, header.Length + entry.UnpackedSize))
				return false;

			using var stream = new FileStream(archivePath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
			stream.Seek(entry.FlagsOffset, SeekOrigin.Begin);
			var flags = stream.ReadByte();
			if (flags < 0)
				return false;

			stream.Seek(entry.FlagsOffset, SeekOrigin.Begin);
			stream.WriteByte((byte)(flags | 1));
			return true;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
		{
			Log.Error("Setting the archive's cubemap flag failed", e);
			return false;
		}
	}

	/// <summary>
	///     Repairs a cubemap whose flags Archive2 wrote over <c>dwCaps</c> instead of <c>dwCaps2</c>.
	///     Only the two header fields change, and the original is kept as <c>.bak</c>.
	///     Returns false if the file doesn't match or can't be written.
	/// </summary>
	public static bool FixCubemapHeader(string path)
	{
		try
		{
			var length = new FileInfo(path).Length;
			DDS dds = new(Path.GetFileName(path), path, null);
			dds.ReadHeader();
			if (dds.IsReadable != true || !TextureChecker.IsDamagedCubemap(dds, length)) return false;

			var backup = path + ".bak";
			if (!File.Exists(backup)) File.Copy(path, backup);

			using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
			Span<byte> caps = stackalloc byte[8];
			stream.Seek(CapsOffset, SeekOrigin.Begin);
			stream.ReadExactly(caps);
			BinaryPrimitives.WriteUInt32LittleEndian(caps,
				(BinaryPrimitives.ReadUInt32LittleEndian(caps) & ~CapsMisplaced) | CapsTexture);
			BinaryPrimitives.WriteUInt32LittleEndian(caps[4..], Caps2Cubemap);
			stream.Seek(CapsOffset, SeekOrigin.Begin);
			stream.Write(caps);
			return true;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			Log.Error("Repairing the cubemap header failed", e);
			return false;
		}
	}
}
