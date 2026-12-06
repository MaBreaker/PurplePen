/* Copyright (c) 2026, Peter Golde
 * All rights reserved.
 *
 * Redistribution and use in source and binary forms, with or without
 * modification, are permitted provided that the following conditions are
 * met:
 *
 * 1. Redistributions of source code must retain the above copyright
 * notice, this list of conditions and the following disclaimer.
 *
 * 2. Redistributions in binary form must reproduce the above copyright
 * notice, this list of conditions and the following disclaimer in the
 * documentation and/or other materials provided with the distribution.
 *
 * 3. Neither the name of Peter Golde, nor "Purple Pen", nor the names
 * of its contributors may be used to endorse or promote products
 * derived from this software without specific prior written permission.
 *
 * THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND
 * CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES,
 * INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF
 * MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
 * DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR
 * CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
 * SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
 * BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
 * SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
 * INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY,
 * WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
 * NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE
 * USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY
 * OF SUCH DAMAGE.
 */

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Xml;
using PurplePen.Graphics2D;
using SkiaSharp;
using Svg.Skia;

namespace PurplePen.MapModel
{
    /// <summary>
    /// Holds an SKBitmap along with its file format and resolution (DPI) metadata.
    /// </summary>
    public class BitmapWithResolution
    {
        /// <summary>The bitmap pixel data.</summary>
        public SKBitmap Bitmap { get; set; }

        /// <summary>The bitmap file format (PNG, JPEG, GIF, etc.).</summary>
        public GraphicsBitmapFormat Format { get; set; }

        /// <summary>Horizontal resolution in dots per inch.</summary>
        public double HorizontalResolution { get; set; }

        /// <summary>Vertical resolution in dots per inch.</summary>
        public double VerticalResolution { get; set; }

        /// <summary>
        /// Creates a new BitmapWithResolution.
        /// </summary>
        /// <param name="bitmap">The bitmap pixel data.</param>
        /// <param name="format">The bitmap file format.</param>
        /// <param name="horizontalResolution">Horizontal resolution in DPI.</param>
        /// <param name="verticalResolution">Vertical resolution in DPI.</param>
        public BitmapWithResolution(SKBitmap bitmap, GraphicsBitmapFormat format, double horizontalResolution, double verticalResolution)
        {
            Bitmap = bitmap;
            Format = format;
            HorizontalResolution = horizontalResolution;
            VerticalResolution = verticalResolution;
        }
    }

    /// <summary>
    /// Holds an SKPixmap along with its file format and resolution (DPI) metadata.
    /// </summary>
    public class PixmapWithResolution
    {
        /// <summary>The pixmap pixel data.</summary>
        public SKPixmap Pixmap { get; set; }

        /// <summary>The bitmap file format (PNG, JPEG, GIF, etc.).</summary>
        public GraphicsBitmapFormat Format { get; set; }

        /// <summary>Horizontal resolution in dots per inch.</summary>
        public double HorizontalResolution { get; set; }

        /// <summary>Vertical resolution in dots per inch.</summary>
        public double VerticalResolution { get; set; }

        /// <summary>
        /// Creates a new PixmapWithResolution.
        /// </summary>
        /// <param name="pixmap">The pixmap pixel data.</param>
        /// <param name="format">The bitmap file format.</param>
        /// <param name="horizontalResolution">Horizontal resolution in DPI.</param>
        /// <param name="verticalResolution">Vertical resolution in DPI.</param>
        public PixmapWithResolution(SKPixmap pixmap, GraphicsBitmapFormat format, double horizontalResolution, double verticalResolution)
        {
            Pixmap = pixmap;
            Format = format;
            HorizontalResolution = horizontalResolution;
            VerticalResolution = verticalResolution;
        }
    }

    /// <summary>
    /// Provides bitmap read/write using SkiaSharp. PNG resolution metadata is preserved
    /// using the PNG pHYs chunk; formats unsupported by SkiaSharp throw an exception.
    /// </summary>
    public static class BitmapIO
    {
        /// <summary>
        /// Reads a bitmap from a stream. Uses SkiaSharp to extract format and DPI metadata,
        /// and SkiaSharp to decode pixel data into SKImageInfo.PlatformColorType with premultiplied alpha.
        /// </summary>
        /// <param name="stream">The stream to read from (need not be seekable).</param>
        /// <returns>A BitmapWithResolution containing the decoded bitmap and its metadata.</returns>
        public static BitmapWithResolution ReadBitmapFromStream(Stream stream)
        {
            byte[] data;
            using (MemoryStream ms = new MemoryStream()) {
                stream.CopyTo(ms);
                data = ms.ToArray();
            }

            //JU: SVG support
            if (IsSvg(data)) {
                using (SKSvg svg = new SKSvg())
                using (MemoryStream svgStream = new MemoryStream(data)) {
                    svg.Load(svgStream);
                    SKPicture picture = svg.Picture;
                    if (picture == null)
                        throw new InvalidDataException("Failed to decode SVG image.");

                    SKRect bounds = picture.CullRect;
                    if (!float.IsFinite(bounds.Left) || !float.IsFinite(bounds.Top) || !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height) ||
                        bounds.Width <= 0 || bounds.Height <= 0 || bounds.Width > int.MaxValue || bounds.Height > int.MaxValue)
                        throw new InvalidDataException("SVG image has invalid dimensions.");

                    int width = (int)Math.Ceiling(bounds.Width);
                    int height = (int)Math.Ceiling(bounds.Height);
                    SKBitmap bitmap = new SKBitmap(new SKImageInfo(width, height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
                    using (SKCanvas canvas = new SKCanvas(bitmap)) {
                        canvas.Translate(-bounds.Left, -bounds.Top);
                        canvas.DrawPicture(picture);
                        canvas.Flush();
                    }

                    return new BitmapWithResolution(bitmap, GraphicsBitmapFormat.Other, 96, 96);
                }
            }

            // JU: Replace vulnerable ImageSharp with SkiaSharp
            using (SKData skData = SKData.CreateCopy(data))
            using (SKCodec codec = SKCodec.Create(skData)) {
                if (codec == null)
                    throw new NotSupportedException("SkiaSharp cannot decode this image format.");

                GraphicsBitmapFormat format = GraphicsBitmapFormatFromSkiaFormat(codec.EncodedFormat);
                if (format == GraphicsBitmapFormat.Unknown)
                    throw new NotSupportedException($"SkiaSharp cannot decode image format {codec.EncodedFormat}.");

                double horizontalDpi = 96;
                double verticalDpi = 96;
                if (format == GraphicsBitmapFormat.PNG)
                    ReadPngResolution(data, ref horizontalDpi, ref verticalDpi);

                SKImageInfo desiredInfo = new SKImageInfo(
                    codec.Info.Width, codec.Info.Height,
                    SKImageInfo.PlatformColorType, SKAlphaType.Premul);
                SKBitmap bitmap = new SKBitmap(desiredInfo);
                SKCodecResult result = codec.GetPixels(desiredInfo, bitmap.GetPixels());
                if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput) {
                    bitmap.Dispose();
                    throw new InvalidDataException($"Failed to decode bitmap: {result}");
                }

                return new BitmapWithResolution(bitmap, format, horizontalDpi, verticalDpi);
            }
        }

        private static bool IsSvg(byte[] data)
        {
            try {
                using (MemoryStream stream = new MemoryStream(data))
                using (XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null })) {
                    while (reader.Read()) {
                        if (reader.NodeType == XmlNodeType.Element)
                            return reader.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch (XmlException) {
                return false;
            }

            return false;
        }

        /// <summary>
        /// Writes a bitmap to a stream in the format and resolution specified by the BitmapWithResolution.
        /// Handles any SKBitmap color type and alpha type by converting internally.
        /// </summary>
        /// <param name="bitmap">The bitmap with format and resolution metadata.</param>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="quality">Encoding quality (0-100), used for JPEG and WebP formats.</param>
        public static void WriteBitmapToStream(BitmapWithResolution bitmap, Stream stream, int quality)
        {
            using (SKPixmap pixmap = bitmap.Bitmap.PeekPixels()) {
                WritePixelsToStream(pixmap, bitmap.Format, bitmap.HorizontalResolution, bitmap.VerticalResolution, stream, quality);
            }
        }

        /// <summary>
        /// Writes a pixmap to a stream in the format and resolution specified by the PixmapWithResolution.
        /// Handles any SKPixmap color type and alpha type by converting internally.
        /// </summary>
        /// <param name="pixmap">The pixmap with format and resolution metadata.</param>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="quality">Encoding quality (0-100), used for JPEG and WebP formats.</param>
        public static void WritePixmapToStream(PixmapWithResolution pixmap, Stream stream, int quality)
        {
            WritePixelsToStream(pixmap.Pixmap, pixmap.Format, pixmap.HorizontalResolution, pixmap.VerticalResolution, stream, quality);
        }

        /// <summary>
        /// Shared implementation for writing pixel data from an SKPixmap to a stream.
        /// </summary>
        private static void WritePixelsToStream(SKPixmap sourcePixmap, GraphicsBitmapFormat format,
            double horizontalDpi, double verticalDpi, Stream stream, int quality)
        {
            // JU: Replace vulnerable ImageSharp with SkiaSharp
            SKEncodedImageFormat skiaFormat;
            switch (format) {
            case GraphicsBitmapFormat.PNG:
                skiaFormat = SKEncodedImageFormat.Png;
                break;
            case GraphicsBitmapFormat.JPEG:
                skiaFormat = SKEncodedImageFormat.Jpeg;
                break;
            case GraphicsBitmapFormat.BMP:
                skiaFormat = SKEncodedImageFormat.Bmp;
                break;
            case GraphicsBitmapFormat.WebP:
                skiaFormat = SKEncodedImageFormat.Webp;
                break;
            case GraphicsBitmapFormat.GIF:
            case GraphicsBitmapFormat.TIFF:
                throw new NotSupportedException($"SkiaSharp does not support encoding {format} images.");
            default:
                throw new ArgumentException($"Unsupported bitmap format for writing: {format}", nameof(format));
            }

            using (SKData encoded = sourcePixmap.Encode(skiaFormat, quality)) {
                if (encoded == null)
                    throw new NotSupportedException($"SkiaSharp could not encode a {format} image.");

                byte[] encodedBytes = encoded.ToArray();
                if (format == GraphicsBitmapFormat.PNG)
                    encodedBytes = AddPngResolution(encodedBytes, horizontalDpi, verticalDpi);

                stream.Write(encodedBytes, 0, encodedBytes.Length);
            }
        }

        private static void ReadPngResolution(byte[] data, ref double horizontalDpi, ref double verticalDpi)
        {
            if (data.Length < 33 || data[0] != 0x89 || data[1] != 0x50 || data[2] != 0x4E || data[3] != 0x47)
                return;

            int offset = 8;
            while (offset + 12 <= data.Length) {
                int length = ReadUInt32(data, offset);
                if (length < 0 || offset + 12 + length > data.Length)
                    return;

                if (length >= 9 && data[offset + 4] == (byte)'p' && data[offset + 5] == (byte)'H' &&
                    data[offset + 6] == (byte)'Y' && data[offset + 7] == (byte)'s') {
                    int pixelsPerMeterX = ReadUInt32(data, offset + 8);
                    int pixelsPerMeterY = ReadUInt32(data, offset + 12);
                    if (data[offset + 16] == 1) {
                        horizontalDpi = Math.Round(pixelsPerMeterX * 0.0254, 1);
                        verticalDpi = Math.Round(pixelsPerMeterY * 0.0254, 1);
                    }
                    return;
                }

                offset += 12 + length;
            }
        }

        private static byte[] AddPngResolution(byte[] png, double horizontalDpi, double verticalDpi)
        {
            if (png.Length < 33 || png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47)
                return png;

            int ihdrLength = ReadUInt32(png, 8);
            int insertOffset = 8 + 12 + ihdrLength;
            if (ihdrLength != 13 || insertOffset > png.Length)
                return png;

            byte[] chunk = new byte[21];
            WriteUInt32(chunk, 0, 9);
            chunk[4] = (byte)'p';
            chunk[5] = (byte)'H';
            chunk[6] = (byte)'Y';
            chunk[7] = (byte)'s';
            WriteUInt32(chunk, 8, (int)Math.Round(horizontalDpi / 0.0254));
            WriteUInt32(chunk, 12, (int)Math.Round(verticalDpi / 0.0254));
            chunk[16] = 1;
            WriteUInt32(chunk, 17, (int)Crc32(chunk, 4, 13));

            byte[] result = new byte[png.Length + chunk.Length];
            Buffer.BlockCopy(png, 0, result, 0, insertOffset);
            Buffer.BlockCopy(chunk, 0, result, insertOffset, chunk.Length);
            Buffer.BlockCopy(png, insertOffset, result, insertOffset + chunk.Length, png.Length - insertOffset);
            return result;
        }

        private static int ReadUInt32(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        }

        private static void WriteUInt32(byte[] data, int offset, int value)
        {
            data[offset] = (byte)(value >> 24);
            data[offset + 1] = (byte)(value >> 16);
            data[offset + 2] = (byte)(value >> 8);
            data[offset + 3] = (byte)value;
        }

        private static uint Crc32(byte[] data, int offset, int length)
        {
            uint crc = 0xFFFFFFFF;
            for (int i = offset; i < offset + length; ++i) {
                crc ^= data[i];
                for (int bit = 0; bit < 8; ++bit)
                    crc = (crc >> 1) ^ (0xEDB88320 & (uint)-(int)(crc & 1));
            }
            return ~crc;
        }

        /// <summary>
        /// Maps a SkiaSharp EncodedImageFormat to a GraphicsBitmapFormat enum value.
        /// </summary>
        private static GraphicsBitmapFormat GraphicsBitmapFormatFromSkiaFormat(SKEncodedImageFormat encodedFormat)
        {
            switch (encodedFormat) {
            case SKEncodedImageFormat.Png:
                return GraphicsBitmapFormat.PNG;
            case SKEncodedImageFormat.Jpeg:
                return GraphicsBitmapFormat.JPEG;
            case SKEncodedImageFormat.Gif:
                return GraphicsBitmapFormat.GIF;
            case SKEncodedImageFormat.Bmp:
                return GraphicsBitmapFormat.BMP;
            case SKEncodedImageFormat.Webp:
                return GraphicsBitmapFormat.WebP;
            default:
                return GraphicsBitmapFormat.Unknown;
            }
        }
    }
}
