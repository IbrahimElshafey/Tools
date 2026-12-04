using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.Versioning;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace AlRajhiParser.Pdf;

/// <summary>One wedge of a pie chart: what it is called, the money behind it and the colour it is drawn in.</summary>
public sealed record ReportSlice(string Label, decimal Value, Color Color);

/// <summary>
/// A paged report surface that ends up as one PDF file.
///
/// Every page is drawn with GDI+ into a bitmap and the bitmap is embedded in the PDF, because GDI+ is
/// the only drawing stack available here that shapes Arabic properly: a PDF text API would print the
/// letters unjoined and in visual order. The categories of a statement are Arabic, so that trade -
/// text that cannot be selected for text that can be read - is the right way round.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ReportCanvas : IDisposable
{
    // A4 at 150 dpi: 21.0 x 29.7 cm.
    public const int PageWidth = 1240;
    public const int PageHeight = 1754;

    private const int Dpi = 150;
    private const int MarginX = 68;
    private const int HeaderHeight = 92;
    private const int FooterHeight = 62;

    /// <summary>Width available between the margins.</summary>
    public const int ContentWidth = PageWidth - 2 * MarginX;

    private static readonly Color Ink = Color.FromArgb(31, 42, 55);
    private static readonly Color Muted = Color.FromArgb(107, 119, 133);
    private static readonly Color Accent = Color.FromArgb(11, 95, 138);
    private static readonly Color Soft = Color.FromArgb(232, 239, 247);
    private static readonly Color Line = Color.FromArgb(214, 223, 234);
    private static readonly Color Stripe = Color.FromArgb(246, 248, 251);

    private static readonly Color[] Palette =
    {
        Color.FromArgb(11, 95, 138), Color.FromArgb(217, 83, 79), Color.FromArgb(92, 184, 92),
        Color.FromArgb(240, 173, 78), Color.FromArgb(91, 192, 222), Color.FromArgb(155, 89, 182),
        Color.FromArgb(22, 160, 133), Color.FromArgb(230, 126, 34), Color.FromArgb(52, 73, 94),
        Color.FromArgb(192, 57, 43), Color.FromArgb(39, 174, 96), Color.FromArgb(142, 68, 173),
        Color.FromArgb(41, 128, 185), Color.FromArgb(211, 84, 0), Color.FromArgb(127, 140, 141),
        Color.FromArgb(243, 156, 18),
    };

    private static readonly FontFamily Family = ResolveFamily();

    private static readonly Font TitleFont = new(Family, 32, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font SectionFont = new(Family, 23, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font BodyFont = new(Family, 19, FontStyle.Regular, GraphicsUnit.Pixel);
    private static readonly Font BodyBoldFont = new(Family, 19, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font SmallFont = new(Family, 15, FontStyle.Regular, GraphicsUnit.Pixel);
    private static readonly Font SmallBoldFont = new(Family, 15, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font KpiValueFont = new(Family, 27, FontStyle.Bold, GraphicsUnit.Pixel);
    private static readonly Font KpiCaptionFont = new(Family, 14, FontStyle.Regular, GraphicsUnit.Pixel);
    private static readonly Font WedgeFont = new(Family, 14, FontStyle.Bold, GraphicsUnit.Pixel);

    private static readonly StringFormat LtrNear = Make(false, StringAlignment.Near);
    private static readonly StringFormat LtrFar = Make(false, StringAlignment.Far);
    private static readonly StringFormat RtlNear = Make(true, StringAlignment.Near);
    private static readonly StringFormat RtlFar = Make(true, StringAlignment.Far);

    private readonly string _arabicTitle;
    private readonly string _englishTitle;
    private readonly string _subtitle;
    private readonly List<Bitmap> _pages = new();

    private Bitmap _bitmap = null!;
    private Graphics _graphics = null!;
    private int _y;

    public ReportCanvas(string arabicTitle, string englishTitle, string subtitle)
    {
        _arabicTitle = arabicTitle;
        _englishTitle = englishTitle;
        _subtitle = subtitle;
        NewPage();
    }

    /// <summary>The number of pages drawn so far.</summary>
    public int PageCount => _pages.Count;

    /// <summary>
    /// The stamp the PDF carries as its creation and modification date. It is the same instant the
    /// report says it was generated at, so rendering one model twice writes the same file.
    /// </summary>
    public DateTime GeneratedAt { get; init; } = DateTime.Now;

    /// <summary>The colour a slice is drawn in, cycling through the palette.</summary>
    public static Color ColorAt(int index) => Palette[((index % Palette.Length) + Palette.Length) % Palette.Length];

    /// <summary>Money with two decimals and a thousands separator, e.g. '12,345.67'.</summary>
    public static string Money(decimal value) => value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Money without decimals, for a table cell that has to stay narrow.</summary>
    public static string Whole(decimal value) => value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    public static bool IsArabic(string text) => text.Any(character => character is >= '\u0600' and <= '\u06FF');

    /// <summary>A bold title band at the top of the first page.</summary>
    public void Cover(string note)
    {
        _y += 24;

        using (var brush = new SolidBrush(Accent)) _graphics.FillRectangle(brush, MarginX, _y, 8, 74);
        Text(_arabicTitle, TitleFont, Ink, MarginX + 24, _y - 6, ContentWidth - 24, 48, RtlNear);
        Text(_englishTitle, BodyFont, Accent, MarginX + 24, _y + 40, ContentWidth - 24, 30, LtrNear);
        _y += 92;

        Text(_subtitle, SmallFont, Muted, MarginX + 24, _y, ContentWidth - 24, 26, LtrNear);
        _y += 32;

        if (note.Length > 0)
        {
            Text(note, SmallFont, Muted, MarginX, _y, ContentWidth, 26, Align(note, false));
            _y += 30;
        }

        _y += 12;
    }

    /// <summary>
    /// A section heading: the Arabic title on the right, its English gloss underneath. The heading is
    /// only drawn when the block that follows it fits too, so a title never ends up alone at the foot
    /// of a page with its chart on the next one.
    /// </summary>
    public void Section(string arabic, string english, int blockHeight = 300)
    {
        Ensure(blockHeight);
        _y += 20;

        using (var brush = new SolidBrush(Accent)) _graphics.FillRectangle(brush, MarginX, _y + 6, 6, 34);
        Text(arabic, SectionFont, Ink, MarginX + 18, _y, ContentWidth - 18, 42, RtlNear);
        _y += 46;

        if (english.Length > 0)
        {
            Text(english, SmallFont, Muted, MarginX + 18, _y, ContentWidth - 18, 24, LtrNear);
            _y += 28;
        }
    }

    /// <summary>A row of figure tiles.</summary>
    public void Kpis(params (string Caption, string Value)[] items)
    {
        if (items.Length == 0) return;

        const int gap = 14;
        const int height = 96;

        Ensure(height + 24);

        var width = (ContentWidth - gap * (items.Length - 1)) / items.Length;
        for (var index = 0; index < items.Length; index++)
        {
            var x = MarginX + index * (width + gap);

            using (var brush = new SolidBrush(Soft)) _graphics.FillRectangle(brush, x, _y, width, height);
            using (var pen = new Pen(Line)) _graphics.DrawRectangle(pen, x, _y, width, height);

            Text(items[index].Value, KpiValueFont, Ink, x + 12, _y + 14, width - 24, 42, Align(items[index].Value, true));
            Text(items[index].Caption, KpiCaptionFont, Muted, x + 12, _y + 60, width - 24, 26, Align(items[index].Caption, true));
        }

        _y += height + 26;
    }

    /// <summary>
    /// A pie chart with a legend. Values are drawn as a share of the slices given, so the caller
    /// decides what 'other' means before calling.
    /// </summary>
    public void Pie(string caption, IReadOnlyList<ReportSlice> slices, string totalCaption, decimal total, int height = 340)
    {
        if (slices.Count == 0) return;

        Ensure(height + (caption.Length > 0 ? 46 : 10));

        if (caption.Length > 0)
        {
            Text(caption, BodyBoldFont, Ink, MarginX, _y, ContentWidth, 32, Align(caption, true));
            _y += 38;
        }

        var sum = slices.Sum(slice => Math.Abs(slice.Value));
        if (sum == 0) sum = 1;

        var diameter = height - 24;
        var pieX = MarginX + 6;
        var pieY = _y + 12;

        var start = -90f;
        foreach (var slice in slices)
        {
            var sweep = (float)(360m * Math.Abs(slice.Value) / sum);
            using var brush = new SolidBrush(slice.Color);
            _graphics.FillPie(brush, new Rectangle(pieX, pieY, diameter, diameter), start, sweep);
            using var pen = new Pen(Color.White, 2f);
            _graphics.DrawPie(pen, new Rectangle(pieX, pieY, diameter, diameter), start, sweep);

            // Only a wedge wide enough to hold the figure gets one; the rest are read off the legend.
            if (sweep >= 20f)
            {
                var middle = (start + sweep / 2f) * Math.PI / 180.0;
                var radius = diameter * 0.31;
                var centreX = pieX + diameter / 2.0 + radius * Math.Cos(middle);
                var centreY = pieY + diameter / 2.0 + radius * Math.Sin(middle);
                var share = (100m * Math.Abs(slice.Value) / sum).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
                var size = Measure(share, WedgeFont, 120, 30, LtrNear);
                Text(share, WedgeFont, Color.White, (int)(centreX - size.Width / 2), (int)(centreY - size.Height / 2), (int)size.Width + 8, (int)size.Height + 6, LtrNear);
            }

            start += sweep;
        }

        var legendX = pieX + diameter + 34;
        var legendWidth = PageWidth - MarginX - legendX;
        Legend(slices, sum, legendX, pieY, legendWidth, diameter);

        if (totalCaption.Length > 0)
        {
            Text($"{totalCaption}: {Money(total)}", SmallBoldFont, Muted, pieX, pieY + diameter + 8, diameter + 20, 26, LtrNear);
        }

        _y = pieY + diameter + 40;
    }

    /// <summary>Horizontal bars: a label, a bar and the figure at the end of it.</summary>
    public void Bars(string caption, IReadOnlyList<(string Label, decimal Value)> items, int rowHeight = 30)
    {
        if (items.Count == 0) return;

        Ensure((caption.Length > 0 ? 40 : 0) + rowHeight * Math.Min(items.Count, 4) + 10);

        if (caption.Length > 0)
        {
            Text(caption, BodyBoldFont, Ink, MarginX, _y, ContentWidth, 32, Align(caption, true));
            _y += 38;
        }

        const int labelWidth = 130;
        const int valueWidth = 130;
        var barArea = ContentWidth - labelWidth - valueWidth - 20;
        var largest = items.Max(item => Math.Abs(item.Value));
        if (largest == 0) largest = 1;

        foreach (var item in items)
        {
            Ensure(rowHeight);

            var width = (int)Math.Max(2, barArea * (double)(Math.Abs(item.Value) / largest));
            Text(item.Label, SmallFont, Ink, MarginX, _y, labelWidth - 10, rowHeight, Align(item.Label, false));
            Text(Money(Math.Abs(item.Value)), SmallFont, Muted, MarginX + ContentWidth - valueWidth, _y, valueWidth, rowHeight, LtrFar);

            using (var brush = new SolidBrush(Soft)) _graphics.FillRectangle(brush, MarginX + labelWidth, _y + 7, barArea, rowHeight - 14);
            using (var brush = new SolidBrush(Accent)) _graphics.FillRectangle(brush, MarginX + labelWidth, _y + 7, width, rowHeight - 14);

            _y += rowHeight;
        }

        _y += 16;
    }

    /// <summary>A table that repeats its header on every page it spills onto.</summary>
    public void Table(IReadOnlyList<string> headers, IReadOnlyList<string?[]> rows, IReadOnlyList<int> weights, IReadOnlyList<bool> numeric)
    {
        if (rows.Count == 0) return;

        const int headerHeight = 40;
        const int rowHeight = 32;

        var totalWeight = weights.Sum();
        var widths = weights.Select(weight => ContentWidth * weight / totalWeight).ToArray();
        widths[^1] = ContentWidth - widths.Take(widths.Length - 1).Sum();

        Ensure(headerHeight + rowHeight * 3);
        DrawHeader();

        var stripe = false;
        foreach (var row in rows)
        {
            if (_y + rowHeight > PageHeight - FooterHeight)
            {
                NewPage();
                DrawHeader();
                stripe = false;
            }

            if (stripe)
            {
                using var brush = new SolidBrush(Stripe);
                _graphics.FillRectangle(brush, MarginX, _y, ContentWidth, rowHeight);
            }

            var x = MarginX;
            for (var column = 0; column < headers.Count && column < row.Length; column++)
            {
                var value = row[column] ?? "";
                var right = column < numeric.Count && numeric[column];
                var font = column == 0 ? SmallBoldFont : SmallFont;
                Text(value, font, column == 0 ? Ink : Muted, x + 8, _y, widths[column] - 16, rowHeight, Align(value, right));
                x += widths[column];
            }

            using (var pen = new Pen(Line)) _graphics.DrawLine(pen, MarginX, _y + rowHeight, MarginX + ContentWidth, _y + rowHeight);

            _y += rowHeight;
            stripe = !stripe;
        }

        _y += 22;
        return;

        void DrawHeader()
        {
            using (var brush = new SolidBrush(Accent)) _graphics.FillRectangle(brush, MarginX, _y, ContentWidth, headerHeight);

            var x = MarginX;
            for (var column = 0; column < headers.Count; column++)
            {
                var right = column < numeric.Count && numeric[column];
                Text(headers[column], SmallBoldFont, Color.White, x + 8, _y, widths[column] - 16, headerHeight, Align(headers[column], right));
                x += widths[column];
            }

            _y += headerHeight;
        }
    }

    /// <summary>A muted paragraph under a chart or table.</summary>
    public void Note(string text)
    {
        if (text.Length == 0) return;

        var size = Measure(text, SmallFont, ContentWidth, 400, Align(text, false));
        Ensure((int)size.Height + 20);
        Text(text, SmallFont, Muted, MarginX, _y, ContentWidth, (int)size.Height + 8, Align(text, false));
        _y += (int)size.Height + 22;
    }

    /// <summary>Starts a new page when the next block does not fit on this one.</summary>
    public void Ensure(int height)
    {
        if (_y + height <= PageHeight - FooterHeight) return;
        NewPage();
    }

    /// <summary>Writes every page into one PDF file and returns its full path.</summary>
    public string Save(string path)
    {
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

        var temporary = new List<string>();
        try
        {
            for (var index = 0; index < _pages.Count; index++) DrawFooter(_pages[index], index + 1);

            var document = new PdfDocument();
            document.Info.Title = _englishTitle;
            document.Info.Subject = _subtitle;
            document.Info.Creator = "AlRajhiParser";
            document.Info.CreationDate = GeneratedAt;
            document.Info.ModificationDate = GeneratedAt;

            foreach (var page in _pages)
            {
                var pdfPage = document.AddPage();
                pdfPage.Width = XUnit.FromMillimeter(210);
                pdfPage.Height = XUnit.FromMillimeter(297);

                // The page is handed to PdfSharp as a PNG file: lossless, so the text stays crisp, and
                // small, because a report page is flat colour and type rather than a photograph.
                var file = Path.Combine(Path.GetTempPath(), $"alrajhi-report-{Guid.NewGuid():N}.png");
                page.Save(file, ImageFormat.Png);
                temporary.Add(file);

                using var graphics = XGraphics.FromPdfPage(pdfPage);
                using var image = XImage.FromFile(file);
                graphics.DrawImage(image, 0, 0, pdfPage.Width.Point, pdfPage.Height.Point);
            }

            document.Save(path);
        }
        finally
        {
            foreach (var file in temporary)
            {
                try { File.Delete(file); } catch (IOException) { }
            }
        }

        return Path.GetFullPath(path);
    }

    public void Dispose()
    {
        _graphics?.Dispose();
        foreach (var page in _pages) page.Dispose();
        _pages.Clear();
    }

    private void NewPage()
    {
        _graphics?.Dispose();

        _bitmap = new Bitmap(PageWidth, PageHeight, PixelFormat.Format24bppRgb);
        _bitmap.SetResolution(Dpi, Dpi);
        _pages.Add(_bitmap);

        _graphics = Graphics.FromImage(_bitmap);
        _graphics.SmoothingMode = SmoothingMode.AntiAlias;
        _graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        _graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        _graphics.Clear(Color.White);

        using (var brush = new SolidBrush(Accent)) _graphics.FillRectangle(brush, 0, 0, PageWidth, HeaderHeight - 20);
        Text(_arabicTitle, BodyBoldFont, Color.White, MarginX, 8, ContentWidth, HeaderHeight - 34, RtlNear);
        Text(_englishTitle, SmallFont, Color.FromArgb(198, 219, 234), MarginX, 34, ContentWidth, HeaderHeight - 60, LtrNear);

        _y = HeaderHeight + 16;
    }

    private void DrawFooter(Bitmap page, int number)
    {
        using var graphics = Graphics.FromImage(page);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        var top = PageHeight - FooterHeight;
        using (var pen = new Pen(Color.FromArgb(150, 160, 172))) graphics.DrawLine(pen, MarginX, top, MarginX + ContentWidth, top);

        var left = $"AlRajhiParser · {_subtitle}";
        var right = $"صفحة {number} من {_pages.Count}";

        using var brush = new SolidBrush(Muted);
        graphics.DrawString(left, SmallFont, brush, new RectangleF(MarginX, top + 8, ContentWidth / 2f, 30), LtrNear);
        graphics.DrawString(right, SmallFont, brush, new RectangleF(MarginX + ContentWidth / 2f, top + 8, ContentWidth / 2f, 30), RtlNear);
    }

    private void Legend(IReadOnlyList<ReportSlice> slices, decimal sum, int x, int y, int width, int height)
    {
        const int rowHeight = 30;
        const int entryWidth = 400;

        // A legend entry stays compact - colour, name and figure together - instead of pushing the
        // figure to the far edge of the page.
        var columns = slices.Count <= 8 ? 1 : 2;
        var perColumn = (int)Math.Ceiling(slices.Count / (double)columns);
        var columnWidth = Math.Min(width / columns, entryWidth);

        for (var index = 0; index < slices.Count; index++)
        {
            var column = index / perColumn;
            var row = index % perColumn;
            var left = x + column * columnWidth;
            var top = y + row * rowHeight;

            var slice = slices[index];
            using (var brush = new SolidBrush(slice.Color)) _graphics.FillRectangle(brush, left, top + 7, 16, 16);
            using (var pen = new Pen(Color.White)) _graphics.DrawRectangle(pen, left, top + 7, 16, 16);

            var label = slice.Label;
            Text(label, SmallFont, Ink, left + 24, top, columnWidth - 24 - 120, rowHeight, Align(label, false));

            var value = $"{Money(Math.Abs(slice.Value))}  ({(sum == 0 ? 0 : 100m * Math.Abs(slice.Value) / sum):0.0}%)";
            Text(value, SmallFont, Muted, left + columnWidth - 116, top, 112, rowHeight, LtrFar);
        }
    }

    private void Text(string text, Font font, Color color, int x, int y, int width, int height, StringFormat format)
    {
        if (text.Length == 0 || width <= 0) return;

        using var brush = new SolidBrush(color);
        _graphics.DrawString(text, font, brush, new RectangleF(x, y, width, height), format);
    }

    private SizeF Measure(string text, Font font, int width, int height, StringFormat format)
        => _graphics.MeasureString(text, font, new SizeF(width, height), format);

    /// <summary>Right-aligned numbers, right-to-left Arabic, left-to-right everything else.</summary>
    private static StringFormat Align(string text, bool right)
        => IsArabic(text) ? (right ? RtlNear : RtlFar) : (right ? LtrFar : LtrNear);

    private static StringFormat Make(bool rightToLeft, StringAlignment alignment)
    {
        var format = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.NoClip)
        {
            Alignment = alignment,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };

        if (rightToLeft) format.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
        return format;
    }

    private static FontFamily ResolveFamily()
    {
        foreach (var name in new[] { "Segoe UI", "Tahoma", "Arial", "DejaVu Sans" })
        {
            try { return new FontFamily(name); }
            catch (ArgumentException) { }
        }

        return new FontFamily(GenericFontFamilies.SansSerif);
    }
}
