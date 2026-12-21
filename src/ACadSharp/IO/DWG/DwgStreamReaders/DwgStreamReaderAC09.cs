using ACadSharp.IO.DWG.DwgStreamReaders;
using System.IO;

namespace ACadSharp.IO.DWG
{
	internal class DwgStreamReaderAC09 : DwgStreamReaderBase
	{
		public DwgStreamReaderAC09(Stream stream, bool resetPosition) : base(stream, resetPosition) { }

		/// <inheritdoc/>
		/// <remarks>
		/// The text is preceded by its length as a raw short.
		/// </remarks>
		public override string ReadVariableText()
		{
			short length = this.ReadShort();
			if (length <= 0)
			{
				return string.Empty;
			}

			return this.ReadString(length, this.Encoding).Replace("\0", "");
		}
	}
}
