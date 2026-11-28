using System;
using System.IO;
using PDFiumCore;
//JU: Replace vulnerable ImageSharp with SkiaSharp
using SkiaSharp;

namespace PurplePen.PdfConverter
{
    // Converts PDF files into PNG bitmaps using PDFium.
    //
    // PDFium keeps process-wide state and is not thread-safe, so all conversions are serialized
    // through a single lock, and the library is initialized once on first use and never torn down.
    // Neither PDFiumCore nor the native pdfium library is loaded until the first conversion.
    //
    // PDFium renders directly into a contiguous SkiaSharp BGRA bitmap, which is then saved as a PNG.
    public static class PdfConversion
    {
        private const int FPDFBitmap_BGRA = 4;      // PDFium bitmap format: 4 bytes per pixel, in the order blue, green, red, alpha.

        private static readonly object pdfiumLock = new object();
        private static bool pdfiumInitialized;

        // Convert a PDF file into a PNG file at the given resolution.
        //   dpi: resolution of the resulting bitmap, in dots per inch (1 to 100000).
        //   sourcePdfFileName: the PDF file to convert.
        //   destinationPngFileName: the PNG file to create. If it contains "%d", every page is converted,
        //       with "%d" replaced by the 1-based page number; otherwise only the first page is converted.
        // Throws an exception describing the problem if the conversion fails.
        public static void Convert(float dpi, string sourcePdfFileName, string destinationPngFileName)
        {
            if (!(dpi >= 1 && dpi <= 100000))
                throw new ArgumentOutOfRangeException(nameof(dpi), dpi, $"Invalid value for dpi: {dpi}");

            if (!File.Exists(sourcePdfFileName))
                throw new FileNotFoundException($"Source PDF '{sourcePdfFileName}' does not exist.", sourcePdfFileName);

            lock (pdfiumLock) {
                if (!pdfiumInitialized) {
                    fpdfview.FPDF_InitLibrary();
                    pdfiumInitialized = true;
                }

                ConvertDocument(dpi, sourcePdfFileName, destinationPngFileName);
            }
        }

        // Convert one or all pages of a PDF document. Must be called with pdfiumLock held.
        private static void ConvertDocument(float dpi, string sourcePdfFileName, string destinationPngFileName)
        {
            FpdfDocumentT document = fpdfview.FPDF_LoadDocument(sourcePdfFileName, null);
            if (document == null) {
                throw new Exception($"Failed to load PDF document: {sourcePdfFileName}");
            }

            try {
                if (destinationPngFileName.Contains("%d")) {
                    // Multi-page convert.
                    int numPages = fpdfview.FPDF_GetPageCount(document);
                    for (int pageNumber = 0; pageNumber < numPages; ++pageNumber) {
                        string destFileName = destinationPngFileName.Replace("%d", (pageNumber + 1).ToString());
                        SavePng(dpi, document, pageNumber, destFileName);
                    }
                }
                else {
                    SavePng(dpi, document, 0, destinationPngFileName);
                }
            }
            finally {
                fpdfview.FPDF_CloseDocument(document);
            }
        }

        // Render one page of a PDF document and save it as a PNG.
        // Must be called with pdfiumLock held.
        private static void SavePng(float dpi, FpdfDocumentT document, int pageNumber, string destFileName)
        {
            double widthInPoints = 0, heightInPoints = 0;
            fpdfview.FPDF_GetPageSizeByIndex(document, pageNumber, ref widthInPoints, ref heightInPoints);

            int pixelWidth = (int)Math.Round(widthInPoints * dpi / 72.0);
            int pixelHeight = (int)Math.Round(heightInPoints * dpi / 72.0);

            FpdfPageT page = fpdfview.FPDF_LoadPage(document, pageNumber);
            if (page == null) {
                throw new Exception($"Failed to load page {pageNumber}");
            }

            try {
                //JU: Replace vulnerable ImageSharp with SkiaSharp
                SKImageInfo imageInfo = new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Opaque);
                using (SKBitmap bitmap = new SKBitmap(imageInfo)) {
                    RenderPage(page, bitmap);

                    using (SKImage image = SKImage.FromBitmap(bitmap))
                    using (SKData encodedPng = image.Encode(SKEncodedImageFormat.Png, 100))
                    using (FileStream output = File.Create(destFileName)) {
                        encodedPng.SaveTo(output);
                    }
                }
            }
            finally {
                fpdfview.FPDF_ClosePage(page);
            }
        }

        //JU: Replace vulnerable ImageSharp with SkiaSharp
        private static void RenderPage(FpdfPageT page, SKBitmap bitmap)
        {
            int width = bitmap.Width;
            int height = bitmap.Height;

            FpdfBitmapT pdfBitmap = fpdfview.FPDFBitmapCreateEx(
                width,
                height,
                FPDFBitmap_BGRA,
                bitmap.GetPixels(),
                bitmap.RowBytes);
            if (pdfBitmap == null) {
                throw new Exception("Failed to create bitmap");
            }

            try {
                // Fill background with white (otherwise it defaults to transparent/black)
                fpdfview.FPDFBitmapFillRect(pdfBitmap, 0, 0, width, height, 0xFFFFFFFF);

                // Parameters: (bitmap_handle, page, start_x, start_y, size_x, size_y, rotation, flags)
                fpdfview.FPDF_RenderPageBitmap(pdfBitmap, page, 0, 0, width, height, 0, 0);
            }
            finally {
                fpdfview.FPDFBitmapDestroy(pdfBitmap);
            }
        }
    }
}
