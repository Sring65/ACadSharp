// Temporary M5G probe: dump the full AC1021 golden structure using the
// reference reader's own decode path. Deleted after M5G is done.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using ACadSharp.IO;
using ACadSharp.IO.DWG.FileHeaders;
using Xunit;

namespace ACadSharp.Tests.IO;

public class M5GProbeTests
{
	private const string Golden = @"D:\soft\_build\acadref\out\ref_dwg_dwg_AC1021.dwg";
	private const string OutDir = @"D:\soft\moonbit\AcadMoonbit\tools";
	private const string Dump = @"D:\soft\moonbit\AcadMoonbit\tools\m5g_probe_dump.txt";

	private static string H(long v) => "0x" + ((ulong)v).ToString("X16");
	private static string H(ulong v) => "0x" + v.ToString("X16");

	private static void DumpProps(StringBuilder sb, string indent, object obj, HashSet<object> seen)
	{
		if (obj == null || seen.Contains(obj))
		{
			sb.AppendLine(indent + (obj == null ? "null" : "<cycle>"));
			return;
		}
		seen.Add(obj);
		Type t = obj.GetType();
		if (obj is IDictionary d)
		{
			sb.AppendLine(indent + $"dict<{t.Name}> ({d.Count})");
			foreach (DictionaryEntry e in d)
			{
				sb.AppendLine(indent + "  key=" + e.Key);
				DumpProps(sb, indent + "    ", e.Value, seen);
			}
			return;
		}
		if (obj is System.Collections.IEnumerable en && !(obj is string))
		{
			sb.AppendLine(indent + $"list<{t.Name}>");
			foreach (var item in en)
			{
				DumpProps(sb, indent + "  ", item, seen);
			}
			return;
		}
		sb.AppendLine(indent + t.Name + " {");
		foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name))
		{
			if (p.DeclaringType == typeof(object)) continue;
			object v;
			try { v = p.GetValue(obj); } catch { v = "<err>"; }
			if (v is string s)
			{
				sb.AppendLine($"  {p.Name} = \"{s}\"");
			}
			else if (v is int or long or uint or ulong or short or ushort or byte or sbyte or bool or float or double or char)
			{
				string extra = v is ulong uu ? H(uu) : v is long ll ? H(ll) : v is uint uu2 ? "0x" + uu2.ToString("X") : "";
				sb.AppendLine($"  {p.Name} = {v} ({extra})");
			}
			else
			{
				sb.AppendLine($"  {p.Name}:");
				DumpProps(sb, "    ", v, seen);
			}
		}
		sb.AppendLine(indent + "}");
	}

	[Fact]
	public void M5G_Ac21_Golden_Probe()
	{
		var sb = new StringBuilder();
		byte[] file = File.ReadAllBytes(Golden);
		sb.AppendLine($"file length = {file.Length} (0x{file.Length:X})");

		var reader = new DwgReader(Golden);
		var mi = typeof(DwgReader).GetMethod("readFileHeader", BindingFlags.NonPublic | BindingFlags.Instance)!;
		var fh = (DwgFileHeaderAC21)mi.Invoke(reader, null);

		// 1. first header raw + tail header equality
		sb.AppendLine("== first header (file 0x00-0x7F) ==");
		for (int i = 0; i < 0x80; i += 16)
		{
			sb.AppendLine(string.Join(" ", file.Skip(i).Take(16).Select(b => b.ToString("X2"))));
		}
		bool tailEq = true;
		for (int i = 0; i < 0x400; i++)
		{
			if (file[0x80 + i] != file[file.Length - 0x400 + i]) { tailEq = false; break; }
		}
		sb.AppendLine($"encodedHeader tail copy (last 0x400) == file[0x80..0x480): {tailEq}");

		// 2. metadata
		sb.AppendLine("== CompressedMetadata ==");
		DumpProps(sb, "", fh.CompressedMetadata, new HashSet<object>());

		// 3. records (pages map)
		sb.AppendLine("== Records (pages map: id -> Seeker/Size), sorted by Seeker ==");
		var records = fh.Records;
		foreach (var kv in records.OrderBy(kv => kv.Value.Seeker))
		{
			sb.AppendLine($"  id={kv.Key,3} Seeker=0x{kv.Value.Seeker:X8} Size=0x{kv.Value.Size:X8} ({kv.Value.Size})");
		}

		// 4. descriptors (sections map)
		sb.AppendLine("== Descriptors (sections map) ==");
		foreach (var kv in fh.Descriptors)
		{
			var d = kv.Value;
			sb.AppendLine($"section \"{d.Name}\"");
			sb.AppendLine($"  CompressedSize={d.CompressedSize} (0x{d.CompressedSize:X}) DecompressedSize={d.DecompressedSize} (0x{d.DecompressedSize:X}) Encrypted={d.Encrypted} HashCode=0x{d.HashCode:X8} Encoding={d.Encoding} PageCount={d.PageCount}");
			foreach (var p in d.LocalSections)
			{
				sb.AppendLine($"  local Offset=0x{p.Offset:X8} Size={p.Size} (0x{p.Size:X}) PN={p.PageNumber} Dec=0x{p.DecompressedSize:X} Comp=0x{p.CompressedSize:X} Checksum={p.Checksum} CRC={p.CRC} Empty={p.IsEmpty}");
			}
		}

		// 5. section images via the reference decode path
		sb.AppendLine("== section image extraction ==");
		var gs = typeof(DwgReader).GetMethod("getSectionBuffer21", BindingFlags.NonPublic | BindingFlags.Instance)!;

		// 5a. raw pages-map stream (decode oracle: what the file actually stores)
		sb.AppendLine("== pages map raw stream (in stream order) ==");
		var gpb = typeof(DwgReader).GetMethod("getPageBuffer", BindingFlags.NonPublic | BindingFlags.Instance)!;
		var cm = fh.CompressedMetadata;
		{
			byte[] pmStream = (byte[])gpb.Invoke(reader, new object[] { cm.PagesMapOffset, cm.PagesMapSizeCompressed, cm.PagesMapSizeUncompressed, cm.PagesMapCorrectionFactor, 0xEF, (Stream)new MemoryStream(file) });
			sb.AppendLine($"  decoded stream length = {pmStream.Length} (0x{pmStream.Length:X})");
			for (int i = 0; i < pmStream.Length; i += 16)
			{
				string hx = string.Join(" ", pmStream.Skip(i).Take(16).Select(b => b.ToString("X2")));
				string note = "";
				if (i % 32 == 0)
				{
					long sz = BitConverter.ToInt64(pmStream, i);
					long id = Math.Abs(BitConverter.ToInt64(pmStream, i + 8));
					note = $"  <- record: size=0x{sz:X} id={id}";
				}
				sb.AppendLine($"  {i:X4}: {hx}{note}");
			}
		}

		// 5b. per-page sanity for enc4 locals
		sb.AppendLine("== page sanity (enc4 deinterleave fit) ==");
		foreach (var kv in fh.Descriptors)
		{
			var d = kv.Value;
			if (d.Encoding != 4) continue;
			foreach (var p in d.LocalSections)
			{
				if (p.IsEmpty) continue;
				var rec = records[p.PageNumber];
				ulong v = p.CompressedSize + 7;
				ulong v1 = v & 0xFFFFFFFFFFF8UL;
				int factor = (int)((v1 + 250) / 251);
				int need = factor * 251;
				long nextSeeker = records.Values.OrderBy(r => r.Seeker).First(r => r.Seeker > rec.Seeker).Seeker;
				long actualExtent = nextSeeker - rec.Seeker;
				bool fit = rec.Size >= need;
				sb.AppendLine($"  {d.Name} PN={p.PageNumber} Seeker=0x{rec.Seeker:X} Size=0x{rec.Size:X} factor={factor} need={need} fit={fit} actualExtent=0x{actualExtent:X}");
			}
		}

		foreach (var kv in fh.Descriptors)
		{
			Stream s = (Stream)gs.Invoke(reader, new object[] { fh, kv.Key });
			byte[] img = new byte[(int)s.Length];
			s.Position = 0;
			int n = 0;
			while (n < img.Length)
			{
				int r = s.Read(img, n, img.Length - n);
				if (r <= 0) break;
				n += r;
			}
			img = img.Take(n).ToArray();
			string safe = kv.Key.Replace(" ", "_");
			string path = Path.Combine(OutDir, $"m5g_{safe}_AC1021.bin");
			File.WriteAllBytes(path, img);
			sb.AppendLine($"  {kv.Key} -> {path} ({img.Length} bytes, 0x{img.Length:X})");
		}

		// 6. header version fields (first 0x30 bytes as u32 LE)
		sb.AppendLine("== first header u32 view ==");
		for (int i = 0; i < 0x30; i += 4)
		{
			uint v = (uint)(file[i] | file[i + 1] << 8 | file[i + 2] << 16 | (uint)file[i + 3] << 24);
			sb.AppendLine($"  0x{i:X2}: 0x{v:X8} ({v})");
		}

		File.WriteAllText(Dump, sb.ToString());
		Assert.True(true);
	}
}
