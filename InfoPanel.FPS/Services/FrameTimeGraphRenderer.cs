using System.IO.Compression;

namespace InfoPanel.FPS.Services
{
    /// <summary>
    /// Renders the recent frame-time history as a PNG (InfoPanel 2.0 draws it as an image
    /// sensor). No drawing library is used: the graph is rasterized into an RGB buffer and
    /// encoded with a minimal PNG writer, so the plugin keeps its dependency set unchanged.
    /// </summary>
    internal static class FrameTimeGraphRenderer
    {
        private const int Width = 480;
        private const int Height = 160;
        private const int Padding = 6;

        private static readonly (byte R, byte G, byte B) Background = (16, 18, 22);
        private static readonly (byte R, byte G, byte B) Grid = (34, 39, 50);
        private static readonly (byte R, byte G, byte B) Axis = (52, 60, 76);
        private static readonly (byte R, byte G, byte B) Good = (78, 205, 122);
        private static readonly (byte R, byte G, byte B) Warn = (232, 190, 82);
        private static readonly (byte R, byte G, byte B) Bad = (240, 96, 96);

        /// <summary>
        /// Renders <paramref name="frameTimesMs"/> (oldest first) to PNG bytes. Returns null
        /// when there is not enough data to draw a line.
        /// </summary>
        public static byte[]? Render(IReadOnlyList<float> frameTimesMs)
        {
            if (frameTimesMs.Count < 2)
                return null;

            var pixels = new byte[Width * Height * 3];
            Fill(pixels, Background);

            float maxValue = 50f;
            foreach (float value in frameTimesMs)
            {
                if (float.IsFinite(value) && value > maxValue)
                    maxValue = value;
            }

            float scaleMax = (float)Math.Ceiling(maxValue / 10.0) * 10f;
            int plotLeft = Padding;
            int plotRight = Width - Padding;
            int plotTop = Padding;
            int plotBottom = Height - Padding;
            int plotWidth = plotRight - plotLeft;
            int plotHeight = plotBottom - plotTop;

            // Grid and reference lines at 60 Hz, 30 Hz and the top of the scale.
            DrawHorizontalLine(pixels, plotLeft, plotRight, ValueToY(60f, scaleMax, plotTop, plotHeight), Grid);
            DrawHorizontalLine(pixels, plotLeft, plotRight, ValueToY(30f, scaleMax, plotTop, plotHeight), Grid);
            DrawHorizontalLine(pixels, plotLeft, plotRight, ValueToY(scaleMax, scaleMax, plotTop, plotHeight), Axis);

            // One bar per column, oldest on the left. Each column takes the newest sample that
            // falls inside it so a 240 Hz capture still produces a continuous line.
            int count = frameTimesMs.Count;
            for (int x = 0; x < plotWidth; x++)
            {
                int start = (int)((long)x * count / plotWidth);
                int end = (int)((long)(x + 1) * count / plotWidth);
                if (end <= start)
                    end = Math.Min(count, start + 1);

                float value = frameTimesMs[start];
                for (int i = start + 1; i < end; i++)
                {
                    if (float.IsFinite(frameTimesMs[i]))
                        value = frameTimesMs[i];
                }

                if (!float.IsFinite(value))
                    continue;

                int column = plotLeft + x;
                int y = ValueToY(value, scaleMax, plotTop, plotHeight);
                var color = value switch
                {
                    <= 18f => Good,
                    <= 33f => Warn,
                    _ => Bad,
                };

                // Dim area under the line, bright 2 px cap on the value.
                for (int fill = y + 2; fill < plotBottom; fill++)
                    SetPixel(pixels, column, fill, (byte)(color.R / 3), (byte)(color.G / 3), (byte)(color.B / 3));

                SetPixel(pixels, column, y, color.R, color.G, color.B);
                if (y + 1 < plotBottom)
                    SetPixel(pixels, column, y + 1, color.R, color.G, color.B);
            }

            return PngWriter.Encode(pixels, Width, Height);
        }

        private static int ValueToY(float value, float scaleMax, int top, int height)
        {
            float normalized = Math.Clamp(value / scaleMax, 0f, 1f);
            int y = top + (int)MathF.Round((1f - normalized) * height);
            return Math.Clamp(y, top, top + height);
        }

        private static void Fill(byte[] pixels, (byte R, byte G, byte B) color)
        {
            for (int i = 0; i < pixels.Length; i += 3)
            {
                pixels[i] = color.R;
                pixels[i + 1] = color.G;
                pixels[i + 2] = color.B;
            }
        }

        private static void DrawHorizontalLine(byte[] pixels, int left, int right, int y, (byte R, byte G, byte B) color)
        {
            if (y < 0 || y >= Height)
                return;

            for (int x = left; x < right && x < Width; x++)
                SetPixel(pixels, x, y, color.R, color.G, color.B);
        }

        private static void SetPixel(byte[] pixels, int x, int y, byte r, byte g, byte b)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height)
                return;

            int offset = (y * Width + x) * 3;
            pixels[offset] = r;
            pixels[offset + 1] = g;
            pixels[offset + 2] = b;
        }

        /// <summary>Minimal truecolor PNG writer (8-bit RGB, no interlace).</summary>
        private static class PngWriter
        {
            private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            private static readonly uint[] CrcTable = BuildCrcTable();

            public static byte[] Encode(byte[] rgb, int width, int height)
            {
                using var output = new MemoryStream();
                output.Write(Signature);

                var header = new byte[13];
                WriteBigEndian(header, 0, (uint)width);
                WriteBigEndian(header, 4, (uint)height);
                header[8] = 8;   // bit depth
                header[9] = 2;   // color type: truecolor
                header[10] = 0;  // compression
                header[11] = 0;  // filter
                header[12] = 0;  // interlace
                WriteChunk(output, "IHDR", header);

                using var raw = new MemoryStream(height * (width * 3 + 1));
                for (int y = 0; y < height; y++)
                {
                    raw.WriteByte(0); // filter: none
                    raw.Write(rgb, y * width * 3, width * 3);
                }

                byte[] compressed;
                using (var deflate = new MemoryStream())
                {
                    using (var zlib = new ZLibStream(deflate, CompressionLevel.Optimal, leaveOpen: true))
                        zlib.Write(raw.GetBuffer(), 0, (int)raw.Length);
                    compressed = deflate.ToArray();
                }

                WriteChunk(output, "IDAT", compressed);
                WriteChunk(output, "IEND", Array.Empty<byte>());
                return output.ToArray();
            }

            private static void WriteChunk(Stream stream, string type, byte[] data)
            {
                var length = new byte[4];
                WriteBigEndian(length, 0, (uint)data.Length);
                stream.Write(length);

                var typeBytes = new byte[4];
                for (int i = 0; i < 4; i++)
                    typeBytes[i] = (byte)type[i];

                stream.Write(typeBytes);
                stream.Write(data);

                uint crc = UpdateCrc(0xFFFFFFFFu, typeBytes);
                crc = UpdateCrc(crc, data) ^ 0xFFFFFFFFu;

                var crcBytes = new byte[4];
                WriteBigEndian(crcBytes, 0, crc);
                stream.Write(crcBytes);
            }

            private static void WriteBigEndian(byte[] buffer, int offset, uint value)
            {
                buffer[offset] = (byte)(value >> 24);
                buffer[offset + 1] = (byte)(value >> 16);
                buffer[offset + 2] = (byte)(value >> 8);
                buffer[offset + 3] = (byte)value;
            }

            private static uint UpdateCrc(uint crc, byte[] data)
            {
                foreach (byte b in data)
                    crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);

                return crc;
            }

            private static uint[] BuildCrcTable()
            {
                var table = new uint[256];
                for (uint i = 0; i < table.Length; i++)
                {
                    uint c = i;
                    for (int k = 0; k < 8; k++)
                        c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;

                    table[i] = c;
                }

                return table;
            }
        }
    }
}
