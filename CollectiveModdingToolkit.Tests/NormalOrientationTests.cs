using System;
using System.Buffers.Binary;
using System.Linq;
using System.Text;
using CollectiveModdingToolkit.Materials;
using CollectiveModdingToolkit.Models;
using CollectiveModdingToolkit.Models.FileTypes;
using CollectiveModdingToolkit.Services;
using Xunit;

namespace CollectiveModdingToolkit.Tests;

public class NormalOrientationTests
{
	private const int Size = 256;

	/// <summary>A BC5 normal map baked from a smooth height field, so its channels are integrable.</summary>
	private static byte[] BakeNormalMap(bool swapped, bool flat = false, bool invertedGreen = false)
	{
		var red = new byte[Size * Size];
		var green = new byte[Size * Size];
		for (var y = 0; y < Size; y++)
		for (var x = 0; x < Size; x++)
		{
			// Slopes of h = 10 sin(0.07x) + 2 sin(0.03y) + 3 sin(0.09x + 0.08y). Mostly horizontal ridges, so red and
			// green differ a lot, plus a diagonal term, which is what tells a flipped green channel apart.
			var u = 0.09 * x + 0.08 * y;
			var p = flat ? 0 : 10 * 0.07 * Math.Cos(0.07 * x) + 3 * 0.09 * Math.Cos(u);
			var q = flat ? 0 : 2 * 0.03 * Math.Cos(0.03 * y) + 3 * 0.08 * Math.Cos(u);
			var length = Math.Sqrt(p * p + q * q + 1);
			red[y * Size + x] = (byte)Math.Round((-p / length * 0.5 + 0.5) * 255);
			green[y * Size + x] = (byte)Math.Round((-q / length * 0.5 + 0.5) * 255);
		}

		if (invertedGreen)
			for (var i = 0; i < green.Length; i++)
				green[i] = (byte)(255 - green[i]);

		if (swapped) (red, green) = (green, red);

		var data = new byte[Size / 4 * (Size / 4) * 16];
		for (var by = 0; by < Size / 4; by++)
		for (var bx = 0; bx < Size / 4; bx++)
		{
			var offset = (by * (Size / 4) + bx) * 16;
			EncodeBc4(red, bx, by, data.AsSpan(offset, 8));
			EncodeBc4(green, bx, by, data.AsSpan(offset + 8, 8));
		}

		return data;
	}

	private static void EncodeBc4(byte[] channel, int bx, int by, Span<byte> block)
	{
		var values = new byte[16];
		for (var i = 0; i < 16; i++) values[i] = channel[(by * 4 + i / 4) * Size + bx * 4 + i % 4];

		int hi = values.Max(), lo = values.Min();
		if (hi == lo) hi = Math.Min(255, lo + 1);

		var palette = new int[8];
		palette[0] = hi;
		palette[1] = lo;
		for (var i = 1; i < 7; i++) palette[i + 1] = ((7 - i) * hi + i * lo) / 7;

		block[0] = (byte)hi;
		block[1] = (byte)lo;
		var bits = 0UL;
		for (var i = 0; i < 16; i++)
		{
			var best = 0;
			for (var j = 1; j < 8; j++)
				if (Math.Abs(palette[j] - values[i]) < Math.Abs(palette[best] - values[i]))
					best = j;

			bits |= (ulong)best << (3 * i);
		}

		for (var i = 0; i < 6; i++) block[2 + i] = (byte)(bits >> (8 * i));
	}

	/// <summary>A DDS header for a single-mip BC5 texture with the given FourCC.</summary>
	private static DDS Header(string fourCC)
	{
		var header = new byte[128];
		Magic.DDS.CopyTo(header);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 124);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), Size);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), Size);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), 1);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(76), 32);
		BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(80), 0x4);
		Encoding.ASCII.GetBytes(fourCC, header.AsSpan(84));
		DDS dds = new("test_n.dds", "test_n.dds", null);
		dds.ReadHeader(header);
		return dds;
	}

	private static string[] Check(byte[] data, string name = @"textures\a\test_n.dds", bool readable = true)
	{
		var dds = Header("BC5U");
		return TextureChecker.Check(dds, name, 128 + data.Length,
				readable ? (offset, count) => data.AsSpan((int)offset, count).ToArray() : null)
			.Select(i => i.Summary)
			.ToArray();
	}

	[Fact]
	public void ConsistentMapIsNotFlagged() =>
		Assert.Equal(NormalOrientation.Consistent, NormalMapAnalyzer.Analyze(BakeNormalMap(false), Size, Size));

	[Fact]
	public void SwappedMapIsDetected() =>
		Assert.Equal(NormalOrientation.Swapped, NormalMapAnalyzer.Analyze(BakeNormalMap(true), Size, Size));

	[Fact]
	public void SwappedAndInvertedMapIsDetectedWithAHint() =>
		Assert.Equal(NormalOrientation.SwappedMaybeInverted,
			NormalMapAnalyzer.Analyze(BakeNormalMap(true, invertedGreen: true), Size, Size));

	[Fact]
	public void InvertedGreenAloneIsNotReported() =>
		Assert.Equal(NormalOrientation.Consistent,
			NormalMapAnalyzer.Analyze(BakeNormalMap(false, invertedGreen: true), Size, Size));

	[Fact]
	public void FlatMapIsInconclusive() =>
		Assert.Equal(NormalOrientation.Inconclusive, NormalMapAnalyzer.Analyze(BakeNormalMap(false, true), Size, Size));

	[Fact]
	public void CheckerWarnsAboutSwappedNormals() =>
		Assert.Contains(Check(BakeNormalMap(true)), static s => s.Contains("may be swapped"));

	[Fact]
	public void CheckerIgnoresConsistentNormals() =>
		Assert.DoesNotContain(Check(BakeNormalMap(false)), static s => s.Contains("swapped"));

	[Fact]
	public void CheckerSkipsWithoutPixelData() =>
		Assert.DoesNotContain(Check(BakeNormalMap(true), readable: false), static s => s.Contains("swapped"));

	[Fact]
	public void CheckerOnlyLooksAtNormalMaps() =>
		Assert.DoesNotContain(Check(BakeNormalMap(true), @"textures\a\test_s.dds"), static s => s.Contains("swapped"));

	[Fact]
	public void PicksTheLargestMipThatIsSmallEnough()
	{
		Assert.Equal((1, 512, 512), NormalMapAnalyzer.PickMip(1024, 1024, 11));
		Assert.Equal((0, 256, 256), NormalMapAnalyzer.PickMip(256, 256, 1));
		Assert.Null(NormalMapAnalyzer.PickMip(32, 32, 6));
		Assert.Null(NormalMapAnalyzer.PickMip(4096, 4096, 1));
	}

	[Fact]
	public void NameBasedFormatProblemsMatchTheSlotRules()
	{
		TextureFacts bc1 = new(TextureFormatClass.Bc1, false);
		Assert.Contains(new TextureProblem(TextureProblemKind.NonStandardFormat, "BC1"),
			TextureSlotRules.EvaluateByName(@"textures\a\x_n.dds", bc1));
		Assert.Empty(TextureSlotRules.EvaluateByName(@"textures\a\x_d.dds", bc1));
		Assert.Empty(TextureSlotRules.EvaluateByName(@"textures\a\x_n.dds", bc1 with { IsCubemap = true }));
	}

	[Fact]
	public void Bc1WithPunchThroughAlphaCountsAsHavingAlpha()
	{
		// 3-color mode (c0 <= c1) with index 3 used is transparent; 4-color mode (c0 > c1) never is.
		byte[] transparent = [0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
		byte[] opaque = [0xFF, 0xFF, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF];
		byte[] threeColorNoIndex3 = [0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00];
		Assert.True(DDS.Bc1HasTransparency(transparent));
		Assert.False(DDS.Bc1HasTransparency(opaque));
		Assert.False(DDS.Bc1HasTransparency(threeColorNoIndex3));

		TextureFacts alpha = new(TextureFormatClass.Bc1, false, true);
		Assert.True(alpha.HasAlpha);
		Assert.Contains(new TextureProblem(TextureProblemKind.UnneededAlpha, "BC1"),
			TextureSlotRules.EvaluateByName(@"textures\a\x_n.dds", alpha));
		Assert.DoesNotContain(TextureProblemKind.MissingAlpha,
			TextureSlotRules.Evaluate(TextureSlotKind.Diffuse, @"textures\a\x_d.dds", alpha, true)
				.ConvertAll(static p => p.Kind));
	}
}
