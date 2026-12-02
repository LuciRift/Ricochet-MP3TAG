using System.Security.Cryptography;

namespace Ricochet.Mp3Tag.Core.Model;

/// <summary>The picture types defined by ID3v2's APIC frame, which every
/// other tag format borrows.</summary>
public enum CoverType
{
    Other = 0,
    FileIcon = 1,
    OtherFileIcon = 2,
    FrontCover = 3,
    BackCover = 4,
    LeafletPage = 5,
    Media = 6,
    LeadArtist = 7,
    Artist = 8,
    Conductor = 9,
    Band = 10,
    Composer = 11,
    Lyricist = 12,
    RecordingLocation = 13,
    DuringRecording = 14,
    DuringPerformance = 15,
    MovieScreenCapture = 16,
    ColouredFish = 17,
    Illustration = 18,
    BandLogo = 19,
    PublisherLogo = 20,
}

/// <summary>One embedded picture.</summary>
public sealed class CoverArt
{
    public CoverArt(byte[] data, string mimeType, CoverType type = CoverType.FrontCover, string description = "")
    {
        Data = data;
        MimeType = string.IsNullOrEmpty(mimeType) ? Sniff(data) : mimeType;
        Type = type;
        Description = description;
        (Width, Height) = ImageSize.Read(data);
    }

    public byte[] Data { get; }

    public string MimeType { get; set; }

    public CoverType Type { get; set; }

    public string Description { get; set; }

    public int Width { get; }

    public int Height { get; }

    public string Extension => MimeType switch
    {
        "image/png" => "png",
        "image/gif" => "gif",
        "image/bmp" => "bmp",
        "image/webp" => "webp",
        _ => "jpg",
    };

    public string Hash => Convert.ToHexString(SHA1.HashData(Data));

    public CoverArt Clone() => new(Data, MimeType, Type, Description);

    public static string TypeName(CoverType type) => type switch
    {
        CoverType.FrontCover => "Front Cover",
        CoverType.BackCover => "Back Cover",
        CoverType.FileIcon => "File Icon",
        CoverType.OtherFileIcon => "Other File Icon",
        CoverType.LeafletPage => "Leaflet Page",
        CoverType.LeadArtist => "Lead Artist",
        CoverType.RecordingLocation => "Recording Location",
        CoverType.DuringRecording => "During Recording",
        CoverType.DuringPerformance => "During Performance",
        CoverType.MovieScreenCapture => "Movie Screen Capture",
        CoverType.ColouredFish => "A Bright Coloured Fish",
        CoverType.BandLogo => "Band Logo",
        CoverType.PublisherLogo => "Publisher Logo",
        _ => type.ToString(),
    };

    public static string Sniff(byte[] data)
    {
        if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return "image/png";
        if (data.Length >= 3 && data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46) return "image/gif";
        if (data.Length >= 2 && data[0] == 0x42 && data[1] == 0x4D) return "image/bmp";
        if (data.Length >= 12 && data[0] == 0x52 && data[1] == 0x49 && data[8] == 0x57 && data[9] == 0x45) return "image/webp";
        return "image/jpeg";
    }
}

/// <summary>Reads an image's pixel size from its header, without decoding it.</summary>
public static class ImageSize
{
    public static (int Width, int Height) Read(byte[] d)
    {
        try
        {
            if (d.Length > 24 && d[0] == 0x89 && d[1] == 0x50)
            {
                return (BigEndian(d, 16), BigEndian(d, 20));
            }
            if (d.Length > 10 && d[0] == 0x47 && d[1] == 0x49)
            {
                return (d[6] | d[7] << 8, d[8] | d[9] << 8);
            }
            if (d.Length > 26 && d[0] == 0x42 && d[1] == 0x4D)
            {
                return (BitConverter.ToInt32(d, 18), Math.Abs(BitConverter.ToInt32(d, 22)));
            }
            if (d.Length > 4 && d[0] == 0xFF && d[1] == 0xD8)
            {
                var i = 2;
                while (i + 9 < d.Length)
                {
                    if (d[i] != 0xFF)
                    {
                        i++;
                        continue;
                    }
                    var marker = d[i + 1];
                    if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                    {
                        return ((d[i + 7] << 8) | d[i + 8], (d[i + 5] << 8) | d[i + 6]);
                    }
                    var length = (d[i + 2] << 8) | d[i + 3];
                    i += 2 + length;
                }
            }
        }
        catch (Exception)
        {
            // A broken header is reported as unknown size.
        }
        return (0, 0);
    }

    private static int BigEndian(byte[] d, int at) => (d[at] << 24) | (d[at + 1] << 16) | (d[at + 2] << 8) | d[at + 3];
}
