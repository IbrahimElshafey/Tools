using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace GitPngTool.Services;

/// <summary>
/// Packs an arbitrary payload into one or more lossless PNG "noise" images and back.
///
/// Every image starts with a 50 byte header stored in the first pixels:
///   magic "GPNG" (4) | version (1) | flags (1) | part index (2, LE) | part count (2, LE)
///   | payload length of this part (8, LE) | SHA-256 of this part's payload (32)
/// The payload follows the header; the remaining pixels are zero padding.
/// </summary>
public static class PngNoiseEncoder
{
    private const int BytesPerPixel = 3;
    private const int HeaderSize = 50;
    private const int MaxImageDimension = 65535;
    private const byte FlagMultipart = 1;

    public static readonly byte[] Magic = { (byte)'G', (byte)'P', (byte)'N', (byte)'G' };
    public const byte FormatVersion = 2;

    /// <summary>Default maximum payload stored in a single image (16 MB).</summary>
    public const long DefaultMaxPartBytes = 16L * 1024 * 1024;

    /// <summary>
    /// Encodes <paramref name="payloadPath"/> into PNG image(s).
    /// Returns the created files; a single file when the payload fits, otherwise
    /// "&lt;name&gt;.partNNofMM.png" parts next to the requested output path.
    /// </summary>
    public static IReadOnlyList<string> EncodePayloadFile(string payloadPath, string outputPngPath, long maxPartBytes = DefaultMaxPartBytes)
    {
        if (!File.Exists(payloadPath))
            throw new FileNotFoundException("Payload file was not found.", payloadPath);
        if (maxPartBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxPartBytes), "maxPartBytes must be positive.");

        using var input = File.OpenRead(payloadPath);
        long totalLength = input.Length;
        int partCount = totalLength == 0
            ? 1
            : (int)((totalLength + maxPartBytes - 1) / maxPartBytes);

        var createdFiles = new List<string>(partCount);

        for (int part = 0; part < partCount; part++)
        {
            long remaining = totalLength - (part * maxPartBytes);
            int partLength = (int)Math.Min(maxPartBytes, Math.Max(0, remaining));

            byte[] data = new byte[partLength];
            ReadExactly(input, data, partLength);

            byte[] imageBytes = new byte[HeaderSize + partLength];
            BuildHeader(part, partCount, data).CopyTo(imageBytes, 0);
            Buffer.BlockCopy(data, 0, imageBytes, HeaderSize, partLength);

            string destination = partCount == 1 ? outputPngPath : BuildPartPath(outputPngPath, part + 1, partCount);
            WritePng(imageBytes, destination);
            createdFiles.Add(destination);
        }

        return createdFiles;
    }

    /// <summary>
    /// Decodes the payload of <paramref name="pngPath"/> (plus sibling parts when multipart)
    /// and writes the concatenated bytes to <paramref name="outputPath"/>.
    /// </summary>
    public static long DecodePayloadToFile(string pngPath, string outputPath)
    {
        string[] partFiles = ResolvePartFiles(pngPath);

        using var output = File.Create(outputPath);
        long total = 0;

        for (int i = 0; i < partFiles.Length; i++)
        {
            byte[] payload = ReadPayload(partFiles[i], out int partIndex, out int partCount);

            if (partIndex != i || partCount != partFiles.Length)
                throw new InvalidDataException($"PNG part '{partFiles[i]}' reports index {partIndex} of {partCount}, which is inconsistent.");

            output.Write(payload, 0, payload.Length);
            total += payload.Length;
        }

        return total;
    }

    /// <summary>Reads the header of a PNG produced by this tool.</summary>
    public static PngPayloadInfo ReadInfo(string pngPath)
    {
        ReadPartHeader(pngPath, out int partIndex, out int partCount, out long length);
        return new PngPayloadInfo(partIndex, partCount, length);
    }

    private static byte[] BuildHeader(int partIndex, int partCount, ReadOnlySpan<byte> data)
    {
        var header = new byte[HeaderSize];
        Magic.CopyTo(header, 0);
        header[4] = FormatVersion;
        header[5] = partCount > 1 ? FlagMultipart : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), (ushort)partIndex);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), (ushort)partCount);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(10), data.Length);
        SHA256.HashData(data, header.AsSpan(18, 32));
        return header;
    }

    private static string BuildPartPath(string outputPngPath, int index, int count)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(outputPngPath)) ?? ".";
        string baseName = Path.GetFileNameWithoutExtension(outputPngPath);
        string fileName = $"{baseName}.part{index.ToString("D2", CultureInfo.InvariantCulture)}of{count.ToString("D2", CultureInfo.InvariantCulture)}.png";
        return Path.Combine(directory, fileName);
    }

    private static void WritePng(byte[] bytes, string outputPath)
    {
        int totalPixels = (int)Math.Ceiling((double)bytes.Length / BytesPerPixel);
        int size = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(totalPixels)));

        if (size > MaxImageDimension)
            throw new InvalidOperationException($"Payload is too large for a single image ({size}px > {MaxImageDimension}px). Lower the maximum part size.");

        string? directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var bitmap = new Bitmap(size, size, PixelFormat.Format24bppRgb);
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        try
        {
            int offset = 0;
            int bytesRemaining = bytes.Length;

            // Copy row by row to account for GDI+ stride alignment.
            for (int y = 0; y < size; y++)
            {
                IntPtr rowPointer = IntPtr.Add(data.Scan0, y * data.Stride);
                int bytesToCopy = Math.Min(size * BytesPerPixel, bytesRemaining);

                if (bytesToCopy > 0)
                {
                    Marshal.Copy(bytes, offset, rowPointer, bytesToCopy);
                    offset += bytesToCopy;
                    bytesRemaining -= bytesToCopy;
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        bitmap.Save(outputPath, ImageFormat.Png);
    }

    private static byte[] ReadPayload(string pngPath, out int partIndex, out int partCount)
    {
        byte[] pixels = ReadPixels(pngPath);
        ReadPartHeader(pixels, pngPath, out partIndex, out partCount, out long length);

        var payload = new byte[(int)length];
        Buffer.BlockCopy(pixels, HeaderSize, payload, 0, (int)length);

        ReadOnlySpan<byte> expected = pixels.AsSpan(18, 32);
        byte[] actual = SHA256.HashData(payload);
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            throw new InvalidDataException($"PNG '{pngPath}' is corrupted: payload hash does not match the header.");

        return payload;
    }

    private static void ReadPartHeader(string pngPath, out int partIndex, out int partCount, out long length)
    {
        byte[] pixels = ReadPixels(pngPath);
        ReadPartHeader(pixels, pngPath, out partIndex, out partCount, out length);
    }

    private static void ReadPartHeader(byte[] pixels, string pngPath, out int partIndex, out int partCount, out long length)
    {
        if (pixels.Length < HeaderSize)
            throw new InvalidDataException($"PNG '{pngPath}' is too small to contain a GitPngTool header.");

        if (!pixels.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException(
                $"PNG '{pngPath}' was not produced by GitPngTool v2 (missing GPNG header). Images created by older versions are not supported.");

        if (pixels[4] != FormatVersion)
            throw new InvalidDataException($"PNG '{pngPath}' uses format version {pixels[4]}; this build supports version {FormatVersion}.");

        partIndex = BinaryPrimitives.ReadUInt16LittleEndian(pixels.AsSpan(6));
        partCount = BinaryPrimitives.ReadUInt16LittleEndian(pixels.AsSpan(8));
        length = BinaryPrimitives.ReadInt64LittleEndian(pixels.AsSpan(10));

        if (partCount == 0 || partIndex >= partCount)
            throw new InvalidDataException($"PNG '{pngPath}' has an invalid part header ({partIndex} of {partCount}).");

        if (length < 0 || length > pixels.Length - HeaderSize)
            throw new InvalidDataException($"PNG '{pngPath}' declares a payload of {length} bytes which exceeds the image capacity.");
    }

    private static byte[] ReadPixels(string pngPath)
    {
        using var bitmap = new Bitmap(pngPath);
        int width = bitmap.Width;
        int height = bitmap.Height;
        int rowBytes = checked(width * BytesPerPixel);
        long totalBytes = (long)rowBytes * height;

        if (totalBytes > int.MaxValue)
            throw new InvalidDataException($"PNG '{pngPath}' is too large to decode ({width}x{height}).");

        var pixels = new byte[(int)totalBytes];
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * rowBytes, rowBytes);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return pixels;
    }

    private static string[] ResolvePartFiles(string pngPath)
    {
        ReadPartHeader(pngPath, out _, out int partCount, out _);

        if (partCount <= 1)
            return new[] { pngPath };

        string fullPath = Path.GetFullPath(pngPath);
        string directory = Path.GetDirectoryName(fullPath)!;
        string fileName = Path.GetFileName(fullPath);

        Match match = Regex.Match(fileName, @"^(?<base>.+)\.part(?<index>\d+)of(?<count>\d+)\.png$", RegexOptions.IgnoreCase);
        if (!match.Success)
            throw new InvalidDataException(
                $"PNG '{fileName}' is part of a {partCount} part archive but its name does not follow the '<name>.partNNofMM.png' pattern.");

        string baseName = match.Groups["base"].Value;
        string countText = match.Groups["count"].Value;
        var partRegex = new Regex(
            "^" + Regex.Escape(baseName) + @"\.part(?<index>\d+)of" + Regex.Escape(countText) + @"\.png$",
            RegexOptions.IgnoreCase);

        var files = new string[partCount];
        foreach (string candidate in Directory.EnumerateFiles(directory, baseName + ".part*of*.png"))
        {
            Match candidateMatch = partRegex.Match(Path.GetFileName(candidate));
            if (!candidateMatch.Success)
                continue;

            int index = int.Parse(candidateMatch.Groups["index"].Value, CultureInfo.InvariantCulture);
            if (index < 1 || index > partCount)
                continue;

            files[index - 1] = candidate;
        }

        for (int i = 0; i < partCount; i++)
        {
            if (files[i] is null)
                throw new FileNotFoundException($"PNG part {i + 1} of {partCount} was not found next to '{fileName}'.");
        }

        return files;
    }

    private static void ReadExactly(Stream stream, byte[] buffer, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int read = stream.Read(buffer, offset, count - offset);
            if (read <= 0)
                throw new EndOfStreamException("The payload file ended unexpectedly.");
            offset += read;
        }
    }
}

public readonly record struct PngPayloadInfo(int PartIndex, int PartCount, long PayloadLength);
