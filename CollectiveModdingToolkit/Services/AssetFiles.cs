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
using System.IO;
using Avalonia.Platform;

namespace CollectiveModdingToolkit.Services;

/// <summary>Opens embedded <c>avares://</c> assets. Tests replace <see cref="Opener" /> because they have no Avalonia app.</summary>
internal static class AssetFiles
{
	internal static Func<Uri, Stream> Opener { get; set; } = static uri => AssetLoader.Open(uri);

	public static Stream Open(Uri uri) => Opener(uri);
}
