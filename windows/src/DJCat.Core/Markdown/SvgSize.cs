using System.Globalization;
using System.Xml;

namespace DJCat.Core.Markdown;

/// <summary>SVG 图片写着的大小。</summary>
public static class SvgSize
{
    /// <returns>不是 SVG 时是 null。没写宽高的用 viewBox 的。</returns>
    public static (double Width, double Height)? Read(byte[] data)
    {
        if (data.AsSpan().TrimStart(" \t\r\n\uFEFF"u8) is not [(byte)'<', ..]) return null;
        try
        {
            using var xml = XmlReader.Create(new MemoryStream(data), new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            if (xml.MoveToContent() != XmlNodeType.Element || xml.LocalName != "svg") return null;
            var box = (xml.GetAttribute("viewBox") ?? "").Split([' ', ',', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(Number).ToArray();
            double? width = Number(xml.GetAttribute("width") ?? ""), height = Number(xml.GetAttribute("height") ?? "");
            if (box is [_, _, > 0 and var w, > 0 and var h]) (width, height) = (width ?? height * w / h ?? w, height ?? width * h / w ?? h);
            return width is > 0 and <= 30000 and var x && height is > 0 and <= 30000 and var y ? (x, y) : (300, 150); // 都没写时浏览器也按 300 × 150
        }
        catch (XmlException) { return null; }

        static double? Number(string text)
        {
            text = text.Trim();
            if (text.EndsWith("px", StringComparison.OrdinalIgnoreCase)) text = text[..^2];
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null; // 百分比等于没写
        }
    }
}
